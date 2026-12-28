using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>بيئة ETA: محاكاة محلية، ما قبل إنتاج، إنتاج.</summary>
    public enum EtaEnvironment
    {
        Simulation = 0,
        PreProduction = 1,
        Production = 2
    }

    /// <summary>حالة مستند عند المنظومة بعد الاستعلام.</summary>
    public enum EtaRemoteStatus
    {
        Unknown = 0,
        Submitted = 1,
        Valid = 2,
        Invalid = 3,
        Rejected = 4,
        Cancelled = 5
    }

    /// <summary>
    /// إعداد بوابة ETA. ClientId/ClientSecret من تسجيل ERP في
    /// بوابة المنظومة لكل بيئة على حدة؛ يُزوَّدان وقت التشغيل
    /// من مخزن أسرار الجهاز ولا يُكتبان في الكود أو القاعدة
    /// نصًا. غيابهما في بيئة حقيقية رفض صريح قبل أي شبكة.
    /// </summary>
    public sealed record EtaGatewayConfig(
        EtaEnvironment Environment,
        string? ClientId = null,
        string? ClientSecret = null)
    {
        /// <summary>عنوان خدمة الهوية الرسمي لكل بيئة.</summary>
        public string IdentityTokenUrl => Environment switch
        {
            EtaEnvironment.PreProduction =>
                "https://id.preprod.eta.gov.eg/connect/token",
            EtaEnvironment.Production =>
                "https://id.eta.gov.eg/connect/token",
            _ => string.Empty
        };

        /// <summary>قاعدة API الرسمية لكل بيئة.</summary>
        public string ApiBaseUrl => Environment switch
        {
            EtaEnvironment.PreProduction =>
                "https://api.preprod.invoicing.eta.gov.eg",
            EtaEnvironment.Production =>
                "https://api.invoicing.eta.gov.eg",
            _ => string.Empty
        };

        public void Validate()
        {
            if (Environment == EtaEnvironment.Simulation) return;
            if (string.IsNullOrWhiteSpace(ClientId)
                || string.IsNullOrWhiteSpace(ClientSecret))
                throw new InvalidOperationException(
                    "بيانات اعتماد ERP لمنظومة ETA غير مكتملة "
                    + "(Client ID/Secret من بوابة المنظومة لهذه "
                    + "البيئة)؛ لن يحدث أي اتصال.");
        }
    }

    /// <summary>نتيجة مستند واحد داخل دفعة إرسال.</summary>
    public sealed record EtaSubmitOutcome(
        string InternalId,
        bool AcceptedForValidation,
        string? EtaUuid,
        string? LongId,
        string? ErrorText);

    /// <summary>
    /// نتيجة دفعة إرسال. القبول هنا يعني دخول التحقق عند
    /// المنظومة بمعرّفها، لا الصحة النهائية؛ الحالة النهائية
    /// تُستعلم لاحقًا (valid/invalid).
    /// </summary>
    public sealed record EtaSubmissionResult(
        string? SubmissionUuid,
        IReadOnlyList<EtaSubmitOutcome> Outcomes,
        bool IsSimulation);

    /// <summary>حالة مستند مستعلَمة من المنظومة أو المحاكاة.</summary>
    public sealed record EtaDocumentStatusResult(
        string EtaUuid,
        EtaRemoteStatus Status,
        string RawStatus,
        string? ValidationText,
        bool IsSimulation);

    /// <summary>خطأ بوابة ETA بلا أي سر أو رمز وصول في نصه.</summary>
    public sealed class EtaGatewayException : InvalidOperationException
    {
        public EtaGatewayException(string message, int? statusCode = null)
            : base(message)
        {
            StatusCode = statusCode;
        }

        public int? StatusCode { get; }
    }

    /// <summary>
    /// بوابة ETA: إرسال مستندات موقعة، استعلام حالة، إلغاء
    /// (المصدّر) ورفض (المستقبِل). التنفيذان: HTTP رسمي
    /// ومحاكاة محلية موسومة؛ المنسّق لا يعرف الفرق إلا من
    /// وسم المحاكاة الذي يجب أن يظهر للمستخدم.
    /// </summary>
    public interface IEtaGateway
    {
        bool IsSimulation { get; }
        EtaEnvironment Environment { get; }

        Task<EtaSubmissionResult> SubmitAsync(
            IReadOnlyList<string> signedDocumentJsons,
            CancellationToken cancellationToken = default);

        Task<EtaDocumentStatusResult> GetDocumentStatusAsync(
            string etaUuid,
            CancellationToken cancellationToken = default);

        Task CancelAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default);

        Task RejectAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// بوابة ETA عبر HTTP الرسمي: رمز OAuth ببيانات ERP
    /// (scope InvoicingAPI) يُخزَّن حتى قبل انتهائه، وإرسال
    /// POST documentsubmissions، وحالة GET documents/{uuid}/details،
    /// وإلغاء/رفض PUT documents/state/{uuid}/state.
    /// لا إعادة محاولة صامتة للإرسال: فشل الشبكة بعد وصول
    /// الطلب قد يعني تسجيلًا عند المنظومة، والإعادة العمياء
    /// ازدواج؛ المنسّق يحجز مفتاح عدم التكرار قبل النداء.
    /// </summary>
    public sealed class EtaHttpGateway : IEtaGateway
    {
        private readonly EtaGatewayConfig _config;
        private readonly HttpClient _http;
        private readonly SemaphoreSlim _tokenGate = new SemaphoreSlim(1, 1);
        private string? _accessToken;
        private DateTimeOffset _tokenExpiresAt = DateTimeOffset.MinValue;

        public EtaHttpGateway(
            EtaGatewayConfig config, HttpClient? httpClient = null)
        {
            _config = config
                ?? throw new ArgumentNullException(nameof(config));
            if (config.Environment == EtaEnvironment.Simulation)
                throw new ArgumentException(
                    "بوابة HTTP لا تعمل ببيئة المحاكاة؛ استخدم "
                    + "EtaSimulationGateway.", nameof(config));
            config.Validate();
            _http = httpClient ?? new HttpClient();
        }

        public bool IsSimulation => false;
        public EtaEnvironment Environment => _config.Environment;

        public async Task<EtaSubmissionResult> SubmitAsync(
            IReadOnlyList<string> signedDocumentJsons,
            CancellationToken cancellationToken = default)
        {
            if (signedDocumentJsons == null
                || signedDocumentJsons.Count == 0)
                throw new ArgumentException(
                    "لا مستندات للإرسال.", nameof(signedDocumentJsons));
            var documents = new JsonArray();
            foreach (var json in signedDocumentJsons)
            {
                var node = JsonNode.Parse(json)
                    ?? throw new ArgumentException(
                        "حمولة مستند ETA غير صالحة JSON.");
                documents.Add(node);
            }
            var body = new JsonObject { ["documents"] = documents };
            using var response = await SendAuthorizedAsync(
                HttpMethod.Post,
                "/api/v1.0/documentsubmissions",
                body.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
            var text = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "إرسال مستندات ETA");
            return ParseSubmission(text);
        }

        public async Task<EtaDocumentStatusResult> GetDocumentStatusAsync(
            string etaUuid,
            CancellationToken cancellationToken = default)
        {
            RequireUuid(etaUuid);
            using var response = await SendAuthorizedAsync(
                HttpMethod.Get,
                "/api/v1.0/documents/"
                    + Uri.EscapeDataString(etaUuid.Trim())
                    + "/details",
                null,
                cancellationToken).ConfigureAwait(false);
            var text = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "استعلام حالة مستند ETA");
            return ParseStatus(etaUuid.Trim(), text);
        }

        public Task CancelAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeStateAsync(etaUuid, "cancelled", reason, cancellationToken);

        public Task RejectAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeStateAsync(etaUuid, "rejected", reason, cancellationToken);

        private async Task ChangeStateAsync(
            string etaUuid, string status, string reason,
            CancellationToken cancellationToken)
        {
            RequireUuid(etaUuid);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException(
                    "سبب الإلغاء/الرفض مطلوب.", nameof(reason));
            var body = new JsonObject
            {
                ["status"] = status,
                ["reason"] = reason.Trim()
            };
            using var response = await SendAuthorizedAsync(
                HttpMethod.Put,
                "/api/v1.0/documents/state/"
                    + Uri.EscapeDataString(etaUuid.Trim())
                    + "/state",
                body.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
            var text = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "تغيير حالة مستند ETA");
        }

        private async Task<HttpResponseMessage> SendAuthorizedAsync(
            HttpMethod method, string path, string? jsonBody,
            CancellationToken cancellationToken)
        {
            var response = await SendWithTokenAsync(
                method, path, jsonBody, forceRefresh: false,
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
                return response;
            // رمز منتهٍ/ملغي رفضته المصادقة قبل معالجة
            // الطلب أصلًا، فتجديد الرمز وإعادة الطلب مرة
            // واحدة لا يزدوج إرسالًا مسجلًا. أي فشل آخر
            // (شبكة/5xx) لا يُعاد هنا إطلاقًا: قد يكون
            // الطلب وصل وسُجّل، والإعادة العمياء ازدواج.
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
                method, _config.ApiBaseUrl + path);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
            if (jsonBody != null)
                request.Content = new StringContent(
                    jsonBody, Encoding.UTF8, "application/json");
            return await _http.SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task<string> AccessTokenAsync(
            bool forceRefresh, CancellationToken cancellationToken)
        {
            if (!forceRefresh && _accessToken != null
                && DateTimeOffset.UtcNow < _tokenExpiresAt)
                return _accessToken;
            await _tokenGate.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                if (!forceRefresh && _accessToken != null
                    && DateTimeOffset.UtcNow < _tokenExpiresAt)
                    return _accessToken;
                if (forceRefresh)
                {
                    _accessToken = null;
                    _tokenExpiresAt = DateTimeOffset.MinValue;
                }
                using var content = new FormUrlEncodedContent(
                    new Dictionary<string, string>
                    {
                        ["grant_type"] = "client_credentials",
                        ["client_id"] = _config.ClientId!,
                        ["client_secret"] = _config.ClientSecret!,
                        ["scope"] = "InvoicingAPI"
                    });
                using var response = await _http.PostAsync(
                    _config.IdentityTokenUrl, content, cancellationToken)
                    .ConfigureAwait(false);
                var text = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                EnsureSuccess(response, text, "مصادقة ETA");
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                _accessToken = root.TryGetProperty(
                        "access_token", out var tokenElement)
                    ? tokenElement.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(_accessToken))
                    throw new EtaGatewayException(
                        "رد مصادقة ETA بلا رمز وصول.");
                var expiresIn = root.TryGetProperty(
                        "expires_in", out var expiresElement)
                    && expiresElement.TryGetInt32(out var seconds)
                    ? seconds
                    : 3600;
                // هامش أمان قبل الانتهاء الفعلي.
                _tokenExpiresAt = DateTimeOffset.UtcNow
                    .AddSeconds(Math.Max(30, expiresIn - 60));
                return _accessToken!;
            }
            finally
            {
                _tokenGate.Release();
            }
        }

        internal static EtaSubmissionResult ParseSubmission(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var outcomes = new List<EtaSubmitOutcome>();
            if (root.TryGetProperty("acceptedDocuments", out var accepted)
                && accepted.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in accepted.EnumerateArray())
                {
                    outcomes.Add(new EtaSubmitOutcome(
                        Text(item, "internalId") ?? string.Empty,
                        true,
                        Text(item, "uuid"),
                        Text(item, "longId"),
                        null));
                }
            }
            if (root.TryGetProperty("rejectedDocuments", out var rejected)
                && rejected.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in rejected.EnumerateArray())
                {
                    outcomes.Add(new EtaSubmitOutcome(
                        Text(item, "internalId") ?? string.Empty,
                        false,
                        null,
                        null,
                        ErrorText(item)));
                }
            }
            return new EtaSubmissionResult(
                Text(root, "submissionUUID"), outcomes, false);
        }

        internal static EtaDocumentStatusResult ParseStatus(
            string etaUuid, string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var raw = Text(root, "status") ?? string.Empty;
            string? validation = null;
            if (root.TryGetProperty("validationResults", out var results))
                validation = results.GetRawText();
            return new EtaDocumentStatusResult(
                etaUuid, MapStatus(raw), raw, validation, false);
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

        private static string? Text(JsonElement obj, string name) =>
            obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static string ErrorText(JsonElement rejectedItem)
        {
            if (!rejectedItem.TryGetProperty("error", out var error))
                return "رفضت المنظومة المستند بلا تفاصيل.";
            var parts = new List<string>();
            var code = Text(error, "code");
            var message = Text(error, "message");
            if (!string.IsNullOrWhiteSpace(code)) parts.Add(code!);
            if (!string.IsNullOrWhiteSpace(message)) parts.Add(message!);
            if (error.TryGetProperty("details", out var details)
                && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    var detailCode = Text(detail, "code");
                    var detailMessage = Text(detail, "message");
                    var target = Text(detail, "target");
                    var joined = string.Join(
                        " ",
                        new[] { target, detailCode, detailMessage }
                            .Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (joined.Length > 0) parts.Add(joined);
                }
            }
            return parts.Count > 0
                ? string.Join("؛ ", parts)
                : error.GetRawText();
        }

        private static void EnsureSuccess(
            HttpResponseMessage response, string body, string action)
        {
            if (response.IsSuccessStatusCode) return;
            var excerpt = (body ?? string.Empty).Trim();
            if (excerpt.Length > 500) excerpt = excerpt[..500];
            throw new EtaGatewayException(
                action + " فشل عند المنظومة (HTTP "
                + (int)response.StatusCode + "): " + excerpt,
                (int)response.StatusCode);
        }

        private static void RequireUuid(string etaUuid)
        {
            if (string.IsNullOrWhiteSpace(etaUuid))
                throw new ArgumentException(
                    "معرّف مستند ETA مطلوب.", nameof(etaUuid));
        }
    }

    /// <summary>
    /// محاكاة بوابة ETA محلية بالكامل: لا شبكة ولا اعتماد ولا
    /// معرّفات حقيقية. المعرّفات مشتقة حتميًا وموسومة SIM،
    /// وإعادة إرسال نفس المستند بنفس الحمولة ترجع نفس
    /// المعرّف، والمستندات المهيأة للرفض ترجع مرفوضة بسببها.
    /// عدّادات النداء تثبت في الاختبار أن المنسّق لا يزدوج.
    /// </summary>
    public sealed class EtaSimulationGateway : IEtaGateway
    {
        private readonly HashSet<string> _rejectInternalIds;
        private readonly Dictionary<string, EtaRemoteStatus> _statusByUuid =
            new Dictionary<string, EtaRemoteStatus>(StringComparer.Ordinal);
        private readonly object _gate = new object();

        public EtaSimulationGateway(
            IEnumerable<string>? rejectInternalIds = null)
        {
            _rejectInternalIds = new HashSet<string>(
                rejectInternalIds ?? Array.Empty<string>(),
                StringComparer.Ordinal);
        }

        public bool IsSimulation => true;
        public EtaEnvironment Environment => EtaEnvironment.Simulation;

        /// <summary>عدد نداءات الإرسال الواصلة للمحاكاة.</summary>
        public int SubmitCallCount { get; private set; }

        /// <summary>عدد المستندات المرسلة للمحاكاة.</summary>
        public int SubmittedDocumentCount { get; private set; }

        public Task<EtaSubmissionResult> SubmitAsync(
            IReadOnlyList<string> signedDocumentJsons,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (signedDocumentJsons == null
                || signedDocumentJsons.Count == 0)
                throw new ArgumentException(
                    "لا مستندات للإرسال.", nameof(signedDocumentJsons));
            lock (_gate)
            {
                SubmitCallCount++;
                SubmittedDocumentCount += signedDocumentJsons.Count;
                var outcomes = new List<EtaSubmitOutcome>();
                foreach (var json in signedDocumentJsons)
                {
                    var internalId = InternalIdOf(json);
                    if (_rejectInternalIds.Contains(internalId))
                    {
                        outcomes.Add(new EtaSubmitOutcome(
                            internalId, false, null, null,
                            "SIMULATION: رفض مهيأ للاختبار."));
                        continue;
                    }
                    var uuid = SimulationUuid(internalId, json);
                    if (!_statusByUuid.ContainsKey(uuid))
                        _statusByUuid[uuid] = EtaRemoteStatus.Valid;
                    outcomes.Add(new EtaSubmitOutcome(
                        internalId, true, uuid,
                        "SIM-" + uuid, null));
                }
                var submissionUuid = "SIMSUB-"
                    + Convert.ToHexString(SHA256.HashData(
                        Encoding.UTF8.GetBytes(
                            string.Join("|", outcomes.Select(
                                o => o.InternalId + ":" + o.EtaUuid)))))
                        .Substring(0, 16);
                return Task.FromResult(new EtaSubmissionResult(
                    submissionUuid, outcomes, true));
            }
        }

        public Task<EtaDocumentStatusResult> GetDocumentStatusAsync(
            string etaUuid,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(etaUuid)
                    || !_statusByUuid.TryGetValue(
                        etaUuid.Trim(), out var status))
                    throw new EtaGatewayException(
                        "محاكاة ETA: معرّف غير معروف «"
                        + etaUuid + "».");
                return Task.FromResult(new EtaDocumentStatusResult(
                    etaUuid.Trim(), status,
                    status.ToString().ToLowerInvariant(),
                    "SIMULATION", true));
            }
        }

        public Task CancelAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeState(etaUuid, reason, EtaRemoteStatus.Cancelled);

        public Task RejectAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeState(etaUuid, reason, EtaRemoteStatus.Rejected);

        private Task ChangeState(
            string etaUuid, string reason, EtaRemoteStatus status)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException(
                    "سبب الإلغاء/الرفض مطلوب.", nameof(reason));
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(etaUuid)
                    || !_statusByUuid.ContainsKey(etaUuid.Trim()))
                    throw new EtaGatewayException(
                        "محاكاة ETA: معرّف غير معروف «"
                        + etaUuid + "».");
                _statusByUuid[etaUuid.Trim()] = status;
            }
            return Task.CompletedTask;
        }

        private static string InternalIdOf(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(
                    "internalID", out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static string SimulationUuid(
            string internalId, string json)
        {
            var hash = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(internalId + "|" + json)));
            return "SIM" + hash.Substring(0, 23);
        }
    }
}
