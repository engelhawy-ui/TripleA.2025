// خطة 4 — مهمتا 76 و77 (موجة ثانية): معالج HTTP البوابة
// ومستمعه الفعلي وتركيب المضيف. المصادقة والجلسات والملفات
// الآمنة في PortalHttpHost.cs؛ المعالج نفسه بلا قاعدة بيانات.
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>
    /// معالج HTTP البوابة: مصادقة رمز، حد معدل، توجيه
    /// /api/v1، وترجمة PortalResult لحالة HTTP. لا قاعدة
    /// بيانات هنا إطلاقًا؛ كل عملية عبر PortalApiService.
    /// </summary>
    public sealed class PortalHttpHandler
    {
        private const int MaxBodyChars = 65536;

        private static readonly JsonSerializerOptions JsonOptions =
            new()
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Converters = { new JsonStringEnumConverter() }
            };

        private readonly PortalApiService _api;
        private readonly PortalSessionStore _sessions;
        private readonly IPortalCredentialVerifier _verifier;
        private readonly IPortalGrantSource _grants;
        private readonly SafePortalDocumentFileStore _files;
        private readonly string _tenantKey;
        private readonly Func<DateTime> _utcNow;
        private readonly object _rateSync = new();
        private readonly Dictionary<string, (DateTime WindowStart,
            int Count)> _rate = new(StringComparer.Ordinal);

        public PortalHttpHandler(
            PortalApiService api, PortalSessionStore sessions,
            IPortalCredentialVerifier verifier,
            IPortalGrantSource grants,
            SafePortalDocumentFileStore files, string tenantKey,
            Func<DateTime>? utcNow = null)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _sessions = sessions
                ?? throw new ArgumentNullException(nameof(sessions));
            _verifier = verifier
                ?? throw new ArgumentNullException(nameof(verifier));
            _grants = grants
                ?? throw new ArgumentNullException(nameof(grants));
            _files = files
                ?? throw new ArgumentNullException(nameof(files));
            if (string.IsNullOrWhiteSpace(tenantKey))
                throw new ArgumentException(
                    "مفتاح شركة المضيف مطلوب.", nameof(tenantKey));
            _tenantKey = tenantKey.Trim();
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        private DateTime NowUtc()
        {
            DateTime now = _utcNow();
            return now.Kind == DateTimeKind.Utc
                ? now
                : DateTime.SpecifyKind(now, DateTimeKind.Utc);
        }

        public async Task<PortalHttpResponse> HandleAsync(
            PortalHttpRequest request,
            CancellationToken cancellationToken = default)
        {
            string corr = Correlation(request);
            try
            {
                return await RouteAsync(request, corr, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // لا استثناء داخلي ولا نصه يعبر الحدود.
                return Error(PortalErrorCode.Internal, corr);
            }
        }

        private async Task<PortalHttpResponse> RouteAsync(
            PortalHttpRequest request, string corr,
            CancellationToken cancellationToken)
        {
            string method = (request.Method ?? string.Empty)
                .Trim().ToUpperInvariant();
            string[] seg = (request.Path ?? string.Empty)
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.UnescapeDataString).ToArray();
            if (request.Body != null
                && request.Body.Length > MaxBodyChars)
                return Error(PortalErrorCode.Validation, corr);
            string? version = request.Header("X-Portal-Api-Version");
            if (version != null && !PortalApiVersion.IsSupported(version))
                return Error(PortalErrorCode.UnsupportedVersion, corr);

            if (seg.Length == 1 && seg[0] == "health"
                && method == "GET")
                return Json(200, new { status = "ok" }, corr);

            if (!IsApi(seg))
                return Error(PortalErrorCode.NotFound, corr);
            seg = seg.Skip(2).ToArray();

            if (seg.Length == 2 && seg[0] == "auth"
                && seg[1] == "login" && method == "POST")
                return await LoginAsync(request, corr, cancellationToken)
                    .ConfigureAwait(false);

            PortalPrincipal? principal = await AuthenticateAsync(
                request, cancellationToken).ConfigureAwait(false);
            if (principal == null)
                return Error(PortalErrorCode.Unauthorized, corr);
            bool isWrite = method != "GET";
            if (!AllowRate(principal, isWrite))
                return Error(PortalErrorCode.RateLimited, corr);

            if (seg.Length == 2 && seg[0] == "auth"
                && seg[1] == "logout" && method == "POST")
            {
                _sessions.Revoke(BearerToken(request));
                return Json(200, new { loggedOut = true }, corr);
            }
            if (seg.Length == 2 && seg[0] == "auth"
                && seg[1] == "tokens" && method == "POST")
                return await IssueTokenAsync(
                    principal, request, corr, cancellationToken)
                    .ConfigureAwait(false);
            if (seg.Length == 1 && seg[0] == "audit"
                && method == "GET")
                return Respond(
                    await _api.GetAuditTrailAsync(
                        principal, PageSize(request), corr,
                        cancellationToken).ConfigureAwait(false),
                    corr);
            if (seg.Length >= 2 && seg[0] == "clients")
                return await ClientRoutesAsync(
                    principal, seg, method, request, corr,
                    cancellationToken).ConfigureAwait(false);
            if (seg.Length >= 2 && seg[0] == "documents")
                return await DocumentRoutesAsync(
                    principal, seg, method, request, corr,
                    cancellationToken).ConfigureAwait(false);
            if (seg.Length >= 2 && seg[0] == "unions")
                return await UnionRoutesAsync(
                    principal, seg, method, request, corr,
                    cancellationToken).ConfigureAwait(false);
            return Error(PortalErrorCode.NotFound, corr);
        }

        private static bool IsApi(string[] seg) =>
            seg.Length >= 2 && seg[0] == "api"
            && seg[1] == "v" + PortalApiVersion.Current;

        // ---------- مصادقة ----------

        private async Task<PortalHttpResponse> LoginAsync(
            PortalHttpRequest request, string corr,
            CancellationToken cancellationToken)
        {
            using JsonDocument? body = ParseBody(request);
            string? username = Text(body, "username");
            string? password = Text(body, "password");
            if (username == null || password == null)
                return Error(PortalErrorCode.Validation, corr);
            if (!AllowLoginRate(username))
                return Error(PortalErrorCode.RateLimited, corr);
            PortalAuthenticatedIdentity? identity =
                await _verifier.VerifyAsync(
                    username, password, cancellationToken)
                    .ConfigureAwait(false);
            if (identity == null)
                return Error(PortalErrorCode.Unauthorized, corr);
            (string token, PortalSessionRecord session) =
                _sessions.Issue(_tenantKey, identity, NowUtc());
            return Json(200, new
            {
                token,
                expiresAtUtc = session.ExpiresAtUtc,
                principalId = session.PrincipalId,
                kind = session.Kind.ToString(),
                officeRole = session.OfficeRole.ToString(),
                displayName = session.DisplayName
            }, corr);
        }

        /// <summary>
        /// إصدار رمز جلسة لعميل/عضو اتحاد له منحة محفوظة؛
        /// فعل مكتب مخوّل بإدارة الوصول وحده، والرمز يُعرض
        /// مرة واحدة في هذا الرد ولا يُحفظ خامًا.
        /// </summary>
        private async Task<PortalHttpResponse> IssueTokenAsync(
            PortalPrincipal principal, PortalHttpRequest request,
            string corr, CancellationToken cancellationToken)
        {
            PortalAccessDecision decision = PortalAuthorization
                .Evaluate(
                    principal, PortalAction.Manage,
                    PortalResourceKind.PortalAccess,
                    new PortalResourceScope
                    {
                        TenantKey = _tenantKey
                    }, NowUtc());
            if (!decision.Allowed)
                return Error(decision.ErrorCode, corr);
            using JsonDocument? body = ParseBody(request);
            string? principalId = Text(body, "principalId");
            string? kindText = Text(body, "kind");
            string displayName = Text(body, "displayName")
                ?? string.Empty;
            if (principalId == null || kindText == null
                || !Enum.TryParse(
                    kindText, ignoreCase: true,
                    out PortalPrincipalKind kind)
                || kind == PortalPrincipalKind.OfficeUser)
                return Error(PortalErrorCode.Validation, corr);
            IReadOnlyList<PortalGrant> grants =
                await _grants.ListGrantsAsync(
                    _tenantKey, principalId, cancellationToken)
                    .ConfigureAwait(false);
            DateTime now = NowUtc();
            if (!grants.Any(g => g.PrincipalKind == kind
                    && g.IsActiveAt(now)))
                return Error(PortalErrorCode.NotFound, corr);
            var identity = new PortalAuthenticatedIdentity(
                principalId, kind, PortalOfficeRole.None,
                displayName);
            (string token, PortalSessionRecord session) =
                _sessions.Issue(_tenantKey, identity, now);
            return Json(201, new
            {
                token,
                expiresAtUtc = session.ExpiresAtUtc,
                principalId = session.PrincipalId,
                kind = session.Kind.ToString()
            }, corr);
        }

        private Task<PortalPrincipal?> AuthenticateAsync(
            PortalHttpRequest request,
            CancellationToken cancellationToken) =>
            AuthenticateTokenAsync(
                BearerToken(request), cancellationToken);

        /// <summary>
        /// مصادقة رمز جلسة لواجهات غير HTTP (Blazor) بنفس
        /// قواعد API حرفيًا: جلسة حية داخل شركة المضيف،
        /// ومنح تُعاد قراءتها الآن فلا تعيش صلاحية مسحوبة.
        /// واجهة ثانية لا تعيد بناء الفاعل بنفسها أبدًا.
        /// </summary>
        public async Task<PortalPrincipal?> AuthenticateTokenAsync(
            string? token,
            CancellationToken cancellationToken = default)
        {
            PortalSessionRecord? session = _sessions.TryGet(
                token, NowUtc());
            if (session == null
                || !string.Equals(
                    session.TenantKey, _tenantKey,
                    StringComparison.Ordinal))
                return null;
            IReadOnlyList<PortalGrant> grants =
                session.Kind == PortalPrincipalKind.OfficeUser
                    ? Array.Empty<PortalGrant>()
                    : await _grants.ListGrantsAsync(
                        _tenantKey, session.PrincipalId,
                        cancellationToken).ConfigureAwait(false);
            return new PortalPrincipal
            {
                PrincipalId = session.PrincipalId,
                TenantKey = session.TenantKey,
                Kind = session.Kind,
                OfficeRole = session.OfficeRole,
                DisplayName = session.DisplayName,
                SessionId = session.SessionId,
                AuthenticatedAtUtc = session.AuthenticatedAtUtc,
                SessionExpiresAtUtc = session.ExpiresAtUtc,
                RevocationVersion = session.RevocationVersion,
                Grants = grants
            };
        }

        private static string? BearerToken(PortalHttpRequest request)
        {
            string? header = request.Header("Authorization");
            if (header == null) return null;
            const string prefix = "Bearer ";
            return header.StartsWith(
                    prefix, StringComparison.OrdinalIgnoreCase)
                ? header.Substring(prefix.Length).Trim()
                : null;
        }

        /// <summary>
        /// حد معدل قراءة لواجهات غير HTTP (Blazor) بنفس
        /// سياسة وعدّاد API: نقل الواجهة لا يفتح بابًا
        /// بلا حد حول الخدمة نفسها.
        /// </summary>
        public bool TryAllowRead(PortalPrincipal principal) =>
            principal != null && AllowRate(principal, false);

        private bool AllowRate(PortalPrincipal principal, bool isWrite)
        {
            PortalRateLimitPolicy policy =
                PortalRateLimitPolicy.DefaultFor(
                    principal.Kind, isWrite);
            return AllowWindow(
                "req|" + principal.PrincipalId + "|"
                    + (isWrite ? "w" : "r"),
                policy.PermitLimit, policy.WindowSeconds);
        }

        private bool AllowLoginRate(string username) =>
            AllowWindow(
                "login|" + username.Trim().ToLowerInvariant(), 10, 60);

        private bool AllowWindow(string key, int limit, int seconds)
        {
            DateTime now = NowUtc();
            lock (_rateSync)
            {
                if (!_rate.TryGetValue(
                        key, out (DateTime Start, int Count) window)
                    || now - window.Start
                        >= TimeSpan.FromSeconds(seconds))
                {
                    _rate[key] = (now, 1);
                    return true;
                }
                if (window.Count >= limit) return false;
                _rate[key] = (window.Start, window.Count + 1);
                return true;
            }
        }

        // ---------- مسارات العميل ----------

        private async Task<PortalHttpResponse> ClientRoutesAsync(
            PortalPrincipal principal, string[] seg, string method,
            PortalHttpRequest request, string corr,
            CancellationToken cancellationToken)
        {
            string clientId = seg[1];
            if (seg.Length == 3 && method == "GET")
            {
                switch (seg[2])
                {
                    case "home":
                        return Respond(await _api.GetClientHomeAsync(
                            principal, clientId, corr,
                            cancellationToken).ConfigureAwait(false),
                            corr);
                    case "statement":
                        return Respond(
                            await _api.GetClientStatementAsync(
                                principal, clientId, Page(request),
                                corr, cancellationToken)
                                .ConfigureAwait(false), corr);
                    case "documents":
                        return Respond(
                            await _api.ListDocumentsAsync(
                                principal, clientId, Page(request),
                                corr, cancellationToken)
                                .ConfigureAwait(false), corr);
                    case "requests":
                        return Respond(
                            await _api.ListClientRequestsAsync(
                                principal, clientId, Page(request),
                                corr, cancellationToken)
                                .ConfigureAwait(false), corr);
                    case "payments":
                        return Respond(
                            await _api.ListPaymentNotificationsAsync(
                                principal, clientId, Page(request),
                                corr, cancellationToken)
                                .ConfigureAwait(false), corr);
                }
            }
            if (seg.Length == 3 && method == "POST"
                && seg[2] == "requests")
            {
                using JsonDocument? body = ParseBody(request);
                var command = new SubmitClientRequestCommand
                {
                    ApiVersion = PortalApiVersion.Current,
                    IdempotencyKey = IdempotencyKey(request, body),
                    CorrelationId = corr,
                    RequestedAtUtc = NowUtc(),
                    ClientId = clientId,
                    Category = EnumValue(
                        body, "category",
                        PortalClientRequestCategory.General),
                    Subject = Text(body, "subject") ?? string.Empty,
                    Body = Text(body, "body") ?? string.Empty
                };
                return Respond(
                    await _api.SubmitClientRequestAsync(
                        principal, command, cancellationToken)
                        .ConfigureAwait(false), corr, created: true);
            }
            if (seg.Length == 3 && method == "POST"
                && seg[2] == "payments")
            {
                using JsonDocument? body = ParseBody(request);
                var command = new NotifyClientPaymentCommand
                {
                    ApiVersion = PortalApiVersion.Current,
                    IdempotencyKey = IdempotencyKey(request, body),
                    CorrelationId = corr,
                    RequestedAtUtc = NowUtc(),
                    ClientId = clientId,
                    Amount = DecimalValue(body, "amount"),
                    Currency = Text(body, "currency")
                        ?? string.Empty,
                    PaidOn = DateValue(body, "paidOn"),
                    Method = Text(body, "method") ?? string.Empty,
                    Reference = Text(body, "reference")
                };
                return Respond(
                    await _api.NotifyPaymentAsync(
                        principal, command, cancellationToken)
                        .ConfigureAwait(false), corr, created: true);
            }
            return Error(PortalErrorCode.NotFound, corr);
        }

        // ---------- مسارات المستند ----------

        private async Task<PortalHttpResponse> DocumentRoutesAsync(
            PortalPrincipal principal, string[] seg, string method,
            PortalHttpRequest request, string corr,
            CancellationToken cancellationToken)
        {
            if (seg.Length == 3 && seg[2] == "ticket"
                && method == "POST")
                return Respond(
                    await _api.RequestDocumentDownloadAsync(
                        principal, seg[1], corr, cancellationToken)
                        .ConfigureAwait(false), corr);
            if (seg.Length == 2 && seg[1] == "download"
                && method == "GET")
            {
                string? ticket = request.Query.TryGetValue(
                    "ticket", out string? value) ? value : null;
                PortalResult<PortalDocumentDownload> result =
                    await _api.RedeemDocumentTicketAsync(
                        principal, ticket, corr, cancellationToken)
                        .ConfigureAwait(false);
                if (!result.Success || result.Value == null)
                    return Error(result.ErrorCode, corr);
                Stream? stream =
                    _files.OpenRead(result.Value.StorageKey);
                if (stream == null)
                    return Error(PortalErrorCode.NotFound, corr);
                var response = new PortalHttpResponse
                {
                    StatusCode = 200,
                    ContentType = string.IsNullOrWhiteSpace(
                            result.Value.Document.ContentType)
                        ? "application/octet-stream"
                        : result.Value.Document.ContentType,
                    BodyStream = stream
                };
                response.Headers["Content-Disposition"] =
                    "attachment; filename=\""
                    + SafeFileName(result.Value.Document) + "\"";
                response.Headers["X-Correlation-Id"] = corr;
                response.Headers["Cache-Control"] = "no-store";
                return response;
            }
            return Error(PortalErrorCode.NotFound, corr);
        }

        private static string SafeFileName(PortalDocumentDto document)
        {
            string ext = document.ContentType switch
            {
                "application/pdf" => ".pdf",
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                _ => string.Empty
            };
            string id = new string(document.DocumentId
                .Where(c => char.IsLetterOrDigit(c) || c == '-'
                    || c == '_').ToArray());
            return (id.Length == 0 ? "document" : id) + ext;
        }

        // ---------- مسارات الاتحاد ----------

        private async Task<PortalHttpResponse> UnionRoutesAsync(
            PortalPrincipal principal, string[] seg, string method,
            PortalHttpRequest request, string corr,
            CancellationToken cancellationToken)
        {
            string unionId = seg[1];
            if (seg.Length == 3 && method == "GET"
                && seg[2] == "announcements")
                return Respond(
                    await _api.ListAnnouncementsAsync(
                        principal, unionId, Page(request), corr,
                        cancellationToken).ConfigureAwait(false), corr);
            if (seg.Length == 3 && method == "GET"
                && seg[2] == "meetings")
                return Respond(
                    await _api.ListMeetingsAsync(
                        principal, unionId, Page(request), corr,
                        cancellationToken).ConfigureAwait(false), corr);
            if (seg.Length >= 4 && seg[2] == "units")
            {
                string unitId = seg[3];
                if (seg.Length == 5 && method == "GET"
                    && seg[4] == "home")
                    return Respond(await _api.GetUnionHomeAsync(
                        principal, unionId, unitId, corr,
                        cancellationToken).ConfigureAwait(false), corr);
                if (seg.Length == 5 && method == "GET"
                    && seg[4] == "maintenance")
                    return Respond(
                        await _api.ListMaintenanceRequestsAsync(
                            principal, unionId, unitId, Page(request),
                            corr, cancellationToken)
                            .ConfigureAwait(false), corr);
                if (seg.Length == 5 && method == "GET"
                    && seg[4] == "resolutions")
                    return Respond(
                        await _api.ListResolutionsAsync(
                            principal, unionId, unitId, Page(request),
                            corr, cancellationToken)
                            .ConfigureAwait(false), corr);
                if (seg.Length == 5 && method == "POST"
                    && seg[4] == "maintenance")
                {
                    using JsonDocument? body = ParseBody(request);
                    var command =
                        new SubmitMaintenanceRequestCommand
                        {
                            ApiVersion = PortalApiVersion.Current,
                            IdempotencyKey =
                                IdempotencyKey(request, body),
                            CorrelationId = corr,
                            RequestedAtUtc = NowUtc(),
                            UnionId = unionId,
                            UnitId = unitId,
                            Title = Text(body, "title")
                                ?? string.Empty,
                            Description = Text(body, "description")
                                ?? string.Empty,
                            Priority = EnumValue(
                                body, "priority",
                                PortalMaintenancePriority.Normal)
                        };
                    return Respond(
                        await _api.SubmitMaintenanceRequestAsync(
                            principal, command, cancellationToken)
                            .ConfigureAwait(false), corr,
                        created: true);
                }
                if (seg.Length == 7 && method == "POST"
                    && seg[4] == "resolutions" && seg[6] == "vote")
                {
                    using JsonDocument? body = ParseBody(request);
                    var command = new CastUnionVoteCommand
                    {
                        ApiVersion = PortalApiVersion.Current,
                        IdempotencyKey =
                            IdempotencyKey(request, body),
                        CorrelationId = corr,
                        RequestedAtUtc = NowUtc(),
                        UnionId = unionId,
                        UnitId = unitId,
                        ResolutionId = seg[5],
                        Choice = EnumValue(
                            body, "choice", PortalVoteChoice.Abstain),
                        ConcurrencyToken =
                            Text(body, "concurrencyToken")
                            ?? string.Empty
                    };
                    return Respond(
                        await _api.CastUnionVoteAsync(
                            principal, command, cancellationToken)
                            .ConfigureAwait(false), corr,
                        created: true);
                }
            }
            return Error(PortalErrorCode.NotFound, corr);
        }

        // ---------- أدوات طلب/رد ----------

        private static string Correlation(PortalHttpRequest request)
        {
            string? value = request.Header("X-Correlation-Id");
            return string.IsNullOrWhiteSpace(value)
                || value.Trim().Length > 128
                ? Guid.NewGuid().ToString("N")
                : value.Trim();
        }

        private static PortalPageRequest Page(PortalHttpRequest request)
        {
            int page = QueryInt(request, "page", 1);
            int size = QueryInt(request, "pageSize", 50);
            return new PortalPageRequest(page, size);
        }

        private static int PageSize(PortalHttpRequest request) =>
            Math.Clamp(QueryInt(request, "take", 200), 1, 1000);

        private static int QueryInt(
            PortalHttpRequest request, string name, int fallback) =>
            request.Query.TryGetValue(name, out string? value)
            && int.TryParse(
                value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : fallback;

        private static JsonDocument? ParseBody(
            PortalHttpRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Body)) return null;
            try
            {
                return JsonDocument.Parse(request.Body);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? Text(JsonDocument? body, string name)
        {
            if (body == null
                || body.RootElement.ValueKind
                    != JsonValueKind.Object
                || !body.RootElement.TryGetProperty(
                    name, out JsonElement value)
                || value.ValueKind != JsonValueKind.String)
                return null;
            string? text = value.GetString();
            return string.IsNullOrWhiteSpace(text)
                ? null
                : text.Trim();
        }

        private static decimal DecimalValue(
            JsonDocument? body, string name)
        {
            if (body != null
                && body.RootElement.ValueKind
                    == JsonValueKind.Object
                && body.RootElement.TryGetProperty(
                    name, out JsonElement value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetDecimal(out decimal parsed))
                return parsed;
            return 0m;
        }

        private static DateTime DateValue(
            JsonDocument? body, string name)
        {
            string? text = Text(body, name);
            return text != null
                && DateTime.TryParse(
                    text, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal
                        | DateTimeStyles.AdjustToUniversal,
                    out DateTime parsed)
                ? parsed
                : default;
        }

        private static T EnumValue<T>(
            JsonDocument? body, string name, T fallback)
            where T : struct, Enum
        {
            if (body == null
                || body.RootElement.ValueKind
                    != JsonValueKind.Object
                || !body.RootElement.TryGetProperty(
                    name, out JsonElement value))
                return fallback;
            if (value.ValueKind == JsonValueKind.String
                && Enum.TryParse(
                    value.GetString(), ignoreCase: true,
                    out T parsed))
                return parsed;
            if (value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out int number)
                && Enum.IsDefined(typeof(T), number))
                return (T)Enum.ToObject(typeof(T), number);
            return fallback;
        }

        private static string IdempotencyKey(
            PortalHttpRequest request, JsonDocument? body) =>
            request.Header("Idempotency-Key")?.Trim()
            ?? Text(body, "idempotencyKey")
            ?? string.Empty;

        private PortalHttpResponse Respond<T>(
            PortalResult<T> result, string corr,
            bool created = false)
        {
            int status = result.Success
                ? (created && !result.IsIdempotentReplay ? 201 : 200)
                : StatusOf(result.ErrorCode);
            return Json(status, result, corr);
        }

        private static int StatusOf(PortalErrorCode code)
        {
            switch (code)
            {
                case PortalErrorCode.Validation:
                case PortalErrorCode.UnsupportedVersion:
                    return 400;
                case PortalErrorCode.Unauthorized:
                    return 401;
                case PortalErrorCode.Forbidden:
                    return 403;
                case PortalErrorCode.NotFound:
                    return 404;
                case PortalErrorCode.Conflict:
                case PortalErrorCode.DuplicateRequest:
                case PortalErrorCode.InProgress:
                    return 409;
                case PortalErrorCode.RateLimited:
                    return 429;
                default:
                    return 500;
            }
        }

        private PortalHttpResponse Error(
            PortalErrorCode code, string corr) =>
            Json(StatusOf(code), new
            {
                success = false,
                errorCode = code.ToString(),
                errorMessageArabic = PortalErrorMessages.For(code),
                correlationId = corr
            }, corr);

        private PortalHttpResponse Json(
            int status, object value, string corr)
        {
            var response = new PortalHttpResponse
            {
                StatusCode = status,
                BodyBytes = JsonSerializer.SerializeToUtf8Bytes(
                    value, JsonOptions)
            };
            response.Headers["X-Correlation-Id"] = corr;
            response.Headers["Cache-Control"] = "no-store";
            return response;
        }
    }

    /// <summary>
    /// مستمع HTTP فعلي (HttpListener من BCL بلا حزم جديدة)
    /// يترجم السياق لطلب المعالج ويبث الرد. الربط صريح من
    /// المستدعي؛ لا بدء تلقائي ولا منفذ افتراضي مفتوح.
    /// </summary>
    public sealed class PortalHttpListenerHost : IDisposable
    {
        private const int MaxBodyBytes = 262144;

        private readonly PortalHttpHandler _handler;
        private readonly HttpListener _listener = new();
        private CancellationTokenSource? _stop;
        private Task? _loop;

        public PortalHttpListenerHost(
            PortalHttpHandler handler, string prefix)
        {
            _handler = handler
                ?? throw new ArgumentNullException(nameof(handler));
            if (string.IsNullOrWhiteSpace(prefix))
                throw new ArgumentException(
                    "بادئة ربط المضيف مطلوبة.", nameof(prefix));
            _listener.Prefixes.Add(
                prefix.EndsWith("/", StringComparison.Ordinal)
                    ? prefix.Trim()
                    : prefix.Trim() + "/");
        }

        public void Start()
        {
            if (_loop != null) return;
            _stop = new CancellationTokenSource();
            _listener.Start();
            _loop = Task.Run(() => LoopAsync(_stop.Token));
        }

        public void Stop()
        {
            _stop?.Cancel();
            try { _listener.Stop(); } catch { }
        }

        public void Dispose()
        {
            Stop();
            _listener.Close();
            _stop?.Dispose();
        }

        private async Task LoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync()
                        .ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
                _ = Task.Run(
                    () => ServeAsync(context), cancellationToken);
            }
        }

        private async Task ServeAsync(HttpListenerContext context)
        {
            PortalHttpResponse? response = null;
            try
            {
                string? body = null;
                if (context.Request.HasEntityBody)
                {
                    if (context.Request.ContentLength64
                        > MaxBodyBytes)
                    {
                        context.Response.StatusCode = 413;
                        context.Response.Close();
                        return;
                    }
                    using var reader = new StreamReader(
                        context.Request.InputStream,
                        Encoding.UTF8);
                    body = await reader.ReadToEndAsync()
                        .ConfigureAwait(false);
                }
                var headers =
                    new Dictionary<string, string>(
                        StringComparer.OrdinalIgnoreCase);
                foreach (string? key in context.Request.Headers.AllKeys)
                {
                    if (key != null)
                        headers[key] =
                            context.Request.Headers[key]
                            ?? string.Empty;
                }
                var query = new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (string? key in
                    context.Request.QueryString.AllKeys)
                {
                    if (key != null)
                        query[key] =
                            context.Request.QueryString[key]
                            ?? string.Empty;
                }
                var request = new PortalHttpRequest(
                    context.Request.HttpMethod,
                    context.Request.Url?.AbsolutePath
                        ?? string.Empty,
                    query, headers, body);
                response = await _handler.HandleAsync(request)
                    .ConfigureAwait(false);
                context.Response.StatusCode = response.StatusCode;
                context.Response.ContentType = response.ContentType;
                foreach (KeyValuePair<string, string> header
                    in response.Headers)
                    context.Response.Headers[header.Key] =
                        header.Value;
                if (response.BodyStream != null)
                {
                    await response.BodyStream.CopyToAsync(
                        context.Response.OutputStream)
                        .ConfigureAwait(false);
                }
                else if (response.BodyBytes.Length > 0)
                {
                    context.Response.ContentLength64 =
                        response.BodyBytes.Length;
                    await context.Response.OutputStream.WriteAsync(
                        response.BodyBytes, 0,
                        response.BodyBytes.Length)
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                try { context.Response.StatusCode = 500; }
                catch { }
            }
            finally
            {
                response?.Dispose();
                try { context.Response.Close(); } catch { }
            }
        }
    }

    /// <summary>مكونات مضيف البوابة المركبة للتشغيل والاختبار.</summary>
    public sealed record PortalApiHostComponents(
        PortalHttpHandler Handler, PortalApiService Api,
        EfPortalStore Store, PortalSessionStore Sessions);

    /// <summary>
    /// تركيب مضيف API المنفصل: مخزن بوابة EF وخدمة تشغيل
    /// حقيقية وحوكمة اتحاد ومتحقق مكتب وجلسات وملفات آمنة،
    /// كلها فوق مصنع DbContext واحد يملكه المستدعي.
    /// </summary>
    public static class PortalApiHostFactory
    {
        public static PortalApiHostComponents Create(
            Func<DbContext> contextFactory, string tenantKey,
            long companyId, string documentRootDirectory,
            Func<DateTime>? utcNow = null)
        {
            var store = new EfPortalStore(contextFactory);
            var operational = new OperationalPortalAccountReadService(
                contextFactory, tenantKey, companyId, utcNow);
            var tickets = new InMemoryPortalDocumentTicketStore();
            var api = new PortalApiService(
                store, operational, utcNow,
                governance: operational, tickets: tickets);
            var sessions = new PortalSessionStore();
            var handler = new PortalHttpHandler(
                api, sessions,
                new EfOfficeCredentialVerifier(contextFactory),
                new EfPortalGrantSource(store),
                new SafePortalDocumentFileStore(
                    documentRootDirectory),
                tenantKey, utcNow);
            return new PortalApiHostComponents(
                handler, api, store, sessions);
        }
    }

}
