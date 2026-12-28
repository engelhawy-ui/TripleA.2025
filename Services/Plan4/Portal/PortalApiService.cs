// خطة 4 — مهمتا 76 و77: طبقة API منفصلة للبوابة فوق خدمات،
// بصلاحيات صفية وتدقيق وعدم تكرار محفوظ.
//
// حدود صريحة:
// - لا HTTP ولا شبكة ولا مصادقة هنا: المضيف المستقبلي (خادم
//   API مستقل) يتحقق من الهوية ويبني PortalPrincipal بمنحه،
//   ثم يستدعي هذه الخدمة. لا خادم يُفتح في هذه الموجة.
// - البوابة/الموبايل لا يصلان لقاعدة البيانات مباشرة أبدًا:
//   يعرفان PortalResult وDTOs فقط. الوصول الوحيد للبيانات
//   عبر IPortalStore (تنفيذه EfPortalStore فوق DbContext
//   بمزوّد SQLite حاليًا وPostgreSQL/Npgsql بعد القطع) وعبر
//   IPortalAccountReadService لبيانات الحساب التشغيلية.
// - الصلاحية صفية قبل أي قراءة: النطاق يُشتق من منح الفاعل
//   ويُفحص بـPortalAuthorization، ونطاق غيرك يُردّ «غير
//   موجود» فلا يتسرب وجود السجل. القوائم تُفلتر في المخزن
//   بالشركة والنطاق، وأسطر الكشف تُعاد فلترتها هنا حتى لو
//   أعادت خدمة القراءة أسطر عميل آخر خطأً (دفاع بعمقين).
// - كل عملية تُدقَّق: سماح ورفض وكتابة وإعادة عدم تكرار،
//   بسلسلة بصمات في المخزن، وبلا نصوص أو مبالغ في التدقيق.
// - الكتابة وعدم تكرارها وتدقيقها في معاملة مخزن واحدة:
//   إعادة الإرسال تعيد نتيجة التنفيذ الأول ولا تنشئ ثانيًا،
//   والصلاحية تُفحص قبل الإعادة فمن سُحبت منحته لا يستلمها.
// - إشعار الدفع إشعار تحقق فقط: لا قيد ولا تغيير رصيد هنا.
// - موجة ثانية: إعلانات/اجتماعات/قرارات/تصويت الاتحاد عبر
//   الخدمة نفسها (الاجتماعات والقرارات والبطاقات من جداول
//   الاتحاد التشغيلية عبر IPortalUnionGovernanceService،
//   والإعلانات من جدول البوابة)، وتذكرة المستند تُستبدل
//   مرة واحدة بملف آمن عند المضيف لا رابطًا دائمًا.
using System.Globalization;
using System.Security.Cryptography;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>سطر كشف موسوم بعميله كما تعيده خدمة قراءة الحساب.</summary>
    public sealed record PortalScopedStatementLine(
        string ClientId, PortalStatementLineDto Line);

    /// <summary>
    /// خدمة قراءة بيانات الحساب التشغيلية (رأس عميل/اتحاد
    /// وكشف) كما سيوفرها المكتب فوق قاعدته. البوابة لا تقرأ
    /// جداول التشغيل بنفسها؛ وكل ما يعود من هنا يُفحص نطاقه
    /// في PortalApiService قبل عرضه.
    /// </summary>
    public interface IPortalAccountReadService
    {
        Task<PortalClientHomeDto?> GetClientHomeAsync(
            string tenantKey, string clientId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalScopedStatementLine>>
            GetStatementLinesAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default);

        Task<PortalUnionHomeDto?> GetUnionHomeAsync(
            string tenantKey, string unionId, string unitId,
            CancellationToken cancellationToken = default);
    }

    /// <summary>خدمة قراءة فارغة صريحة حتى يربط المكتب خدمته.</summary>
    public sealed class EmptyPortalAccountReadService
        : IPortalAccountReadService
    {
        public Task<PortalClientHomeDto?> GetClientHomeAsync(
            string tenantKey, string clientId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PortalClientHomeDto?>(null);

        public Task<IReadOnlyList<PortalScopedStatementLine>>
            GetStatementLinesAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PortalScopedStatementLine>>(
                Array.Empty<PortalScopedStatementLine>());

        public Task<PortalUnionHomeDto?> GetUnionHomeAsync(
            string tenantKey, string unionId, string unitId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PortalUnionHomeDto?>(null);
    }

    /// <summary>سطر تدقيق كما تعرضه الخدمة للمكتب (بلا حمولات).</summary>
    public sealed record PortalAuditEntryDto
    {
        public long Sequence { get; init; }
        public DateTime AtUtc { get; init; }
        public string PrincipalId { get; init; } = string.Empty;
        public PortalPrincipalKind PrincipalKind { get; init; }
        public string Operation { get; init; } = string.Empty;
        public PortalResourceKind ResourceKind { get; init; }
        public PortalAction Action { get; init; }
        public string? ClientId { get; init; }
        public string? UnionId { get; init; }
        public string? UnitId { get; init; }
        public string? ResourceId { get; init; }
        public bool Allowed { get; init; }
        public PortalErrorCode ErrorCode { get; init; }
        public bool IsIdempotentReplay { get; init; }
        public string CorrelationId { get; init; } = string.Empty;
        public string PreviousHash { get; init; } = string.Empty;
        public string Hash { get; init; } = string.Empty;
    }

    /// <summary>طلب إلحاق سطر تدقيق؛ التسلسل والبصمة مسؤولية المخزن.</summary>
    public sealed record PortalAuditAppend
    {
        public string TenantKey { get; init; } = string.Empty;
        public DateTime AtUtc { get; init; }
        public string PrincipalId { get; init; } = string.Empty;
        public PortalPrincipalKind PrincipalKind { get; init; }
        public string Operation { get; init; } = string.Empty;
        public PortalResourceKind ResourceKind { get; init; }
        public PortalAction Action { get; init; }
        public string? ClientId { get; init; }
        public string? UnionId { get; init; }
        public string? UnitId { get; init; }
        public string? ResourceId { get; init; }
        public bool Allowed { get; init; }
        public PortalErrorCode ErrorCode { get; init; }
        public bool IsIdempotentReplay { get; init; }
        public string CorrelationId { get; init; } = string.Empty;
    }

    /// <summary>
    /// دفعة كتابة واحدة ذرية: سجل العمل (طلب/إشعار/صيانة)
    /// وسجل عدم تكراره وسطر تدقيقه يُحفظون معًا أو لا يُحفظ
    /// أيٌّ منهم.
    /// </summary>
    public sealed record PortalWriteBatch
    {
        public PortalClientRequestDto? ClientRequest { get; init; }
        public string? ClientRequestClientId { get; init; }
        public PortalPaymentNotificationDto? PaymentNotification
        {
            get; init;
        }
        public string? PaymentClientId { get; init; }
        public PortalMaintenanceRequestDto? MaintenanceRequest
        {
            get; init;
        }
        public string? MaintenanceUnionId { get; init; }
        /// <summary>بطاقة تصويت وحدة تُحفظ في المعاملة نفسها.</summary>
        public PortalUnionVoteWrite? UnionVote { get; init; }
        public PortalIdempotencyRecord Idempotency { get; init; } =
            new();
        public PortalAuditAppend Audit { get; init; } = new();
    }

    /// <summary>
    /// بطاقة تصويت كما تحققت منها خدمة الحوكمة التشغيلية:
    /// المعرّفات الرقمية للقرار والوحدة حتى يحفظ المخزن
    /// البطاقة في معاملة عدم التكرار والتدقيق نفسها.
    /// </summary>
    public sealed record PortalUnionVoteWrite(
        long ResolutionNumericId, long UnitNumericId,
        PortalVoteChoice Choice);

    /// <summary>
    /// مستند ونطاقه ومفتاح تخزينه كما يعرفها المخزن، لا كما
    /// يدّعيها الطالب. مفتاح التخزين داخلي للمضيف وحده ولا
    /// يعبر في أي DTO أو رد HTTP.
    /// </summary>
    public sealed record PortalStoredDocument(
        string TenantKey, string ClientId, PortalDocumentDto Document,
        string StorageKey = "");

    /// <summary>تعارض حفظ في المخزن (قيد فريد/تزامن) بلا تفاصيل داخلية.</summary>
    public sealed class PortalStoreConflictException : Exception
    {
        public PortalStoreConflictException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// حدود مخزن البوابة الوحيدة. كل استعلام مفلتر بالشركة
    /// والنطاق في توقيعه نفسه، فلا توجد طريقة «اجلب الكل ثم
    /// فلتر في الواجهة». التنفيذ فوق EF/PostgreSQL في
    /// EfPortalStore، وأي تنفيذ آخر يلتزم العقود نفسها.
    /// </summary>
    public interface IPortalStore
    {
        Task<PortalIdempotencyRecord?> FindIdempotencyAsync(
            PortalIdempotencyScope scope,
            CancellationToken cancellationToken = default);

        /// <summary>حفظ دفعة كتابة ذريًا؛ التعارض يرمي PortalStoreConflictException.</summary>
        Task CommitWriteAsync(
            PortalWriteBatch batch,
            CancellationToken cancellationToken = default);

        Task AppendAuditAsync(
            PortalAuditAppend audit,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalAuditEntryDto>> ListAuditAsync(
            string tenantKey, int take,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalClientRequestDto>>
            ListClientRequestsAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default);

        Task<PortalClientRequestDto?> GetClientRequestAsync(
            string tenantKey, string clientId, string requestId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalPaymentNotificationDto>>
            ListPaymentNotificationsAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default);

        Task<PortalPaymentNotificationDto?> GetPaymentNotificationAsync(
            string tenantKey, string clientId, string notificationId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalMaintenanceRequestDto>>
            ListMaintenanceRequestsAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default);

        Task<PortalMaintenanceRequestDto?> GetMaintenanceRequestAsync(
            string tenantKey, string unionId, string unitId,
            string maintenanceRequestId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalDocumentDto>> ListDocumentsAsync(
            string tenantKey, string clientId,
            CancellationToken cancellationToken = default);

        Task<PortalStoredDocument?> GetDocumentAsync(
            string tenantKey, string documentId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalAnnouncementDto>>
            ListAnnouncementsAsync(
                string tenantKey, string unionId,
                CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// تذكرة تنزيل مستند قصيرة العمر تصدر بعد الصلاحية
    /// والتدقيق. استبدالها بالملف نفسه مسؤولية مضيف الخادم
    /// لاحقًا؛ لا رابط دائم ولا مسار خادم يعبر هنا.
    /// </summary>
    public sealed record PortalDocumentTicket(
        string DocumentId, string Ticket, DateTime ExpiresAtUtc);

    /// <summary>
    /// خدمة API البوابة المنفصلة: كل عملية بوابة عميل/مالك/
    /// اتحاد تمر من هنا — جلسة، صلاحية صفية، عدم تكرار،
    /// تدقيق — ولا طريق آخر للبيانات.
    /// </summary>
    public sealed partial class PortalApiService
    {
        public const string OpClientHome = "portal.client.home";
        public const string OpClientStatement = "portal.client.statement";
        public const string OpClientDocuments = "portal.client.documents";
        public const string OpDocumentDownload = "portal.document.download";
        public const string OpSubmitClientRequest = "portal.client.request.submit";
        public const string OpListClientRequests = "portal.client.request.list";
        public const string OpNotifyPayment = "portal.client.payment.notify";
        public const string OpListPayments = "portal.client.payment.list";
        public const string OpUnionHome = "portal.union.home";
        public const string OpSubmitMaintenance = "portal.union.maintenance.submit";
        public const string OpListMaintenance = "portal.union.maintenance.list";
        public const string OpAuditTrail = "portal.audit.list";
        public const string OpUnionAnnouncements =
            "portal.union.announcements";
        public const string OpUnionMeetings = "portal.union.meetings";
        public const string OpUnionResolutions =
            "portal.union.resolutions";
        public const string OpCastVote = "portal.union.vote.cast";
        public const string OpDocumentRedeem =
            "portal.document.redeem";

        private static readonly TimeSpan DocumentTicketLifetime =
            TimeSpan.FromMinutes(5);

        private readonly IPortalStore _store;
        private readonly IPortalAccountReadService _accounts;
        private readonly IPortalUnionGovernanceService _governance;
        private readonly IPortalDocumentTicketStore _tickets;
        private readonly Func<DateTime> _utcNow;

        public PortalApiService(
            IPortalStore store,
            IPortalAccountReadService? accounts = null,
            Func<DateTime>? utcNow = null,
            IPortalUnionGovernanceService? governance = null,
            IPortalDocumentTicketStore? tickets = null)
        {
            _store = store
                ?? throw new ArgumentNullException(nameof(store));
            _accounts = accounts ?? new EmptyPortalAccountReadService();
            _governance = governance
                ?? new EmptyPortalUnionGovernanceService();
            _tickets = tickets
                ?? new InMemoryPortalDocumentTicketStore();
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        // ---------- قراءة بوابة العميل ----------

        public async Task<PortalResult<PortalClientHomeDto>>
            GetClientHomeAsync(
                PortalPrincipal? principal, string? clientId,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.ClientFile,
                ClientScope(principal, clientId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<PortalClientHomeDto>(
                    principal, OpClientHome, PortalAction.Read,
                    PortalResourceKind.ClientFile, clientId, null, null,
                    null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            PortalClientHomeDto? home = await _accounts
                .GetClientHomeAsync(
                    principal!.TenantKey, clientId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            // خدمة قراءة تعيد عميلًا آخر لا تُعرض أبدًا.
            if (home == null || !Same(home.ClientId, clientId))
                return await Denied<PortalClientHomeDto>(
                    principal, OpClientHome, PortalAction.Read,
                    PortalResourceKind.ClientFile, clientId, null, null,
                    null, PortalErrorCode.NotFound, corr, now,
                    cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpClientHome, PortalAction.Read,
                PortalResourceKind.ClientFile, clientId, null, null,
                home.ClientId, true, PortalErrorCode.None, false,
                corr, now, cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalClientHomeDto>.Ok(home, corr);
        }

        public async Task<PortalResult<
            PortalPageResult<PortalStatementLineDto>>>
            GetClientStatementAsync(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.ClientStatement,
                ClientScope(principal, clientId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalStatementLineDto>>(
                    principal, OpClientStatement, PortalAction.Read,
                    PortalResourceKind.ClientStatement, clientId, null,
                    null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalScopedStatementLine> lines =
                await _accounts.GetStatementLinesAsync(
                    principal!.TenantKey, clientId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            // إعادة فلترة صريحة: سطر عميل آخر لا يعبر ولو
            // أعادته خدمة القراءة ضمن النتيجة.
            List<PortalStatementLineDto> own = lines
                .Where(l => Same(l.ClientId, clientId))
                .Select(l => l.Line)
                .OrderBy(l => l.Date)
                .ThenBy(l => l.LineId, StringComparer.Ordinal)
                .ToList();
            await AuditAsync(principal, OpClientStatement,
                PortalAction.Read, PortalResourceKind.ClientStatement,
                clientId, null, null, null, true,
                PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalPageResult<PortalStatementLineDto>>
                .Ok(Page(own, page), corr);
        }

        public async Task<PortalResult<
            PortalPageResult<PortalDocumentDto>>> ListDocumentsAsync(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.ClientDocument,
                ClientScope(principal, clientId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<PortalPageResult<PortalDocumentDto>>(
                    principal, OpClientDocuments, PortalAction.Read,
                    PortalResourceKind.ClientDocument, clientId, null,
                    null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalDocumentDto> documents = await _store
                .ListDocumentsAsync(
                    principal!.TenantKey, clientId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            List<PortalDocumentDto> visible = documents
                .Where(d => d.ExpiresAtUtc == null
                    || d.ExpiresAtUtc.Value > now)
                .OrderByDescending(d => d.UploadedAtUtc)
                .ToList();
            await AuditAsync(principal, OpClientDocuments,
                PortalAction.Read, PortalResourceKind.ClientDocument,
                clientId, null, null, null, true,
                PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalPageResult<PortalDocumentDto>>
                .Ok(Page(visible, page), corr);
        }

        public async Task<PortalResult<PortalDocumentTicket>>
            RequestDocumentDownloadAsync(
                PortalPrincipal? principal, string? documentId,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            DateTime now = NowUtc();
            if (principal == null || !principal.IsSessionValidAt(now)
                || string.IsNullOrWhiteSpace(documentId))
                return await Denied<PortalDocumentTicket>(
                    principal, OpDocumentDownload, PortalAction.Download,
                    PortalResourceKind.ClientDocument, null, null, null,
                    documentId,
                    principal == null
                        || !principal.IsSessionValidAt(now)
                        ? PortalErrorCode.Unauthorized
                        : PortalErrorCode.NotFound,
                    corr, now, cancellationToken).ConfigureAwait(false);
            PortalStoredDocument? stored = await _store.GetDocumentAsync(
                principal.TenantKey, documentId.Trim(),
                cancellationToken).ConfigureAwait(false);
            if (stored == null
                || (stored.Document.ExpiresAtUtc != null
                    && stored.Document.ExpiresAtUtc.Value <= now))
                return await Denied<PortalDocumentTicket>(
                    principal, OpDocumentDownload, PortalAction.Download,
                    PortalResourceKind.ClientDocument, null, null, null,
                    documentId, PortalErrorCode.NotFound, corr, now,
                    cancellationToken).ConfigureAwait(false);
            // النطاق من السجل نفسه لا من ادعاء الطالب: مستند
            // عميل آخر يُردّ «غير موجود» لا «ممنوع».
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                principal, PortalAction.Download,
                PortalResourceKind.ClientDocument,
                new PortalResourceScope
                {
                    TenantKey = stored.TenantKey,
                    ClientId = stored.ClientId
                }, now);
            if (!decision.Allowed)
                return await Denied<PortalDocumentTicket>(
                    principal, OpDocumentDownload, PortalAction.Download,
                    PortalResourceKind.ClientDocument, stored.ClientId,
                    null, null, documentId, decision.ErrorCode, corr,
                    now, cancellationToken).ConfigureAwait(false);
            string ticket = Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            DateTime ticketExpires = now.Add(DocumentTicketLifetime);
            _tickets.Issue(
                ticket, principal.TenantKey, principal.PrincipalId,
                stored.Document.DocumentId, ticketExpires);
            await AuditAsync(principal, OpDocumentDownload,
                PortalAction.Download, PortalResourceKind.ClientDocument,
                stored.ClientId, null, null, stored.Document.DocumentId,
                true, PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalDocumentTicket>.Ok(
                new PortalDocumentTicket(
                    stored.Document.DocumentId, ticket,
                    ticketExpires), corr);
        }

        public async Task<PortalResult<
            PortalPageResult<PortalClientRequestDto>>>
            ListClientRequestsAsync(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.ClientRequest,
                ClientScope(principal, clientId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalClientRequestDto>>(
                    principal, OpListClientRequests, PortalAction.Read,
                    PortalResourceKind.ClientRequest, clientId, null,
                    null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalClientRequestDto> requests =
                await _store.ListClientRequestsAsync(
                    principal!.TenantKey, clientId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpListClientRequests,
                PortalAction.Read, PortalResourceKind.ClientRequest,
                clientId, null, null, null, true,
                PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalPageResult<PortalClientRequestDto>>
                .Ok(Page(requests
                    .OrderByDescending(r => r.CreatedAtUtc).ToList(),
                    page), corr);
        }

        public async Task<PortalResult<
            PortalPageResult<PortalPaymentNotificationDto>>>
            ListPaymentNotificationsAsync(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.PaymentNotification,
                ClientScope(principal, clientId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalPaymentNotificationDto>>(
                    principal, OpListPayments, PortalAction.Read,
                    PortalResourceKind.PaymentNotification, clientId,
                    null, null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalPaymentNotificationDto> payments =
                await _store.ListPaymentNotificationsAsync(
                    principal!.TenantKey, clientId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpListPayments,
                PortalAction.Read,
                PortalResourceKind.PaymentNotification, clientId, null,
                null, null, true, PortalErrorCode.None, false, corr,
                now, cancellationToken).ConfigureAwait(false);
            return PortalResult<
                PortalPageResult<PortalPaymentNotificationDto>>.Ok(
                Page(payments
                    .OrderByDescending(p => p.CreatedAtUtc).ToList(),
                    page), corr);
        }

        // ---------- قراءة بوابة الاتحاد ----------

        public async Task<PortalResult<PortalUnionHomeDto>>
            GetUnionHomeAsync(
                PortalPrincipal? principal, string? unionId,
                string? unitId, string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.UnionUnit,
                UnionScope(principal, unionId, unitId),
                out DateTime now);
            if (!decision.Allowed)
                return await Denied<PortalUnionHomeDto>(
                    principal, OpUnionHome, PortalAction.Read,
                    PortalResourceKind.UnionUnit, null, unionId, unitId,
                    null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            PortalUnionHomeDto? home = await _accounts
                .GetUnionHomeAsync(
                    principal!.TenantKey, unionId!.Trim(),
                    unitId!.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (home == null || !Same(home.UnionId, unionId)
                || !Same(home.UnitId, unitId))
                return await Denied<PortalUnionHomeDto>(
                    principal, OpUnionHome, PortalAction.Read,
                    PortalResourceKind.UnionUnit, null, unionId, unitId,
                    null, PortalErrorCode.NotFound, corr, now,
                    cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpUnionHome, PortalAction.Read,
                PortalResourceKind.UnionUnit, null, unionId, unitId,
                home.UnitId, true, PortalErrorCode.None, false, corr,
                now, cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalUnionHomeDto>.Ok(home, corr);
        }

        public async Task<PortalResult<
            PortalPageResult<PortalMaintenanceRequestDto>>>
            ListMaintenanceRequestsAsync(
                PortalPrincipal? principal, string? unionId,
                string? unitId, PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.MaintenanceRequest,
                UnionScope(principal, unionId, unitId),
                out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalMaintenanceRequestDto>>(
                    principal, OpListMaintenance, PortalAction.Read,
                    PortalResourceKind.MaintenanceRequest, null, unionId,
                    unitId, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalMaintenanceRequestDto> requests =
                await _store.ListMaintenanceRequestsAsync(
                    principal!.TenantKey, unionId!.Trim(),
                    unitId!.Trim(), cancellationToken)
                .ConfigureAwait(false);
            // فلترة وحدة صريحة فوق فلترة المخزن.
            List<PortalMaintenanceRequestDto> own = requests
                .Where(r => Same(r.UnitId, unitId))
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToList();
            await AuditAsync(principal, OpListMaintenance,
                PortalAction.Read,
                PortalResourceKind.MaintenanceRequest, null, unionId,
                unitId, null, true, PortalErrorCode.None, false, corr,
                now, cancellationToken).ConfigureAwait(false);
            return PortalResult<
                PortalPageResult<PortalMaintenanceRequestDto>>.Ok(
                Page(own, page), corr);
        }


        // ---------- كتابات idempotent ----------

        public async Task<PortalResult<PortalClientRequestDto>>
            SubmitClientRequestAsync(
                PortalPrincipal? principal,
                SubmitClientRequestCommand? command,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(command?.CorrelationId);
            DateTime now = NowUtc();
            PortalErrorCode gate = WriteGate(
                principal, command, PortalAction.Create,
                PortalResourceKind.ClientRequest,
                ClientScope(principal, command?.ClientId), now);
            if (gate != PortalErrorCode.None)
                return await Denied<PortalClientRequestDto>(
                    principal, OpSubmitClientRequest, PortalAction.Create,
                    PortalResourceKind.ClientRequest, command?.ClientId,
                    null, null, null, gate, corr, now, cancellationToken)
                    .ConfigureAwait(false);

            string fingerprint = PortalIdempotency.ComputeFingerprint(
                string.Join("|", OpSubmitClientRequest,
                    command!.ClientId.Trim(),
                    ((int)command.Category).ToString(
                        CultureInfo.InvariantCulture),
                    command.Subject.Trim(), command.Body.Trim()));
            PortalIdempotencyScope scope = Scope(
                principal!, OpSubmitClientRequest,
                command.IdempotencyKey);
            PortalResult<PortalClientRequestDto>? replay =
                await ReplayAsync<PortalClientRequestDto>(
                    principal!, OpSubmitClientRequest,
                    PortalResourceKind.ClientRequest, command.ClientId,
                    null, null, scope, fingerprint, corr, now,
                    reference => _store.GetClientRequestAsync(
                        principal!.TenantKey, command.ClientId.Trim(),
                        reference, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            if (replay != null) return replay;

            var dto = new PortalClientRequestDto
            {
                RequestId = NewId("REQ"),
                Category = command.Category,
                Subject = command.Subject.Trim(),
                Body = command.Body.Trim(),
                Status = PortalClientRequestStatus.Open,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            return await CommitAsync(
                principal!, OpSubmitClientRequest,
                PortalResourceKind.ClientRequest, command.ClientId,
                null, null, dto.RequestId, scope, fingerprint, corr,
                now,
                new PortalWriteBatch
                {
                    ClientRequest = dto,
                    ClientRequestClientId = command.ClientId.Trim()
                }, dto, cancellationToken).ConfigureAwait(false);
        }

        public async Task<PortalResult<PortalPaymentNotificationDto>>
            NotifyPaymentAsync(
                PortalPrincipal? principal,
                NotifyClientPaymentCommand? command,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(command?.CorrelationId);
            DateTime now = NowUtc();
            PortalErrorCode gate = WriteGate(
                principal, command, PortalAction.Create,
                PortalResourceKind.PaymentNotification,
                ClientScope(principal, command?.ClientId), now);
            if (gate != PortalErrorCode.None)
                return await Denied<PortalPaymentNotificationDto>(
                    principal, OpNotifyPayment, PortalAction.Create,
                    PortalResourceKind.PaymentNotification,
                    command?.ClientId, null, null, null, gate, corr, now,
                    cancellationToken).ConfigureAwait(false);

            string fingerprint = PortalIdempotency.ComputeFingerprint(
                string.Join("|", OpNotifyPayment,
                    command!.ClientId.Trim(),
                    command.Amount.ToString(
                        "0.00", CultureInfo.InvariantCulture),
                    command.Currency.Trim().ToUpperInvariant(),
                    command.PaidOn.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    command.Method.Trim(),
                    (command.Reference ?? string.Empty).Trim()));
            PortalIdempotencyScope scope = Scope(
                principal!, OpNotifyPayment, command.IdempotencyKey);
            PortalResult<PortalPaymentNotificationDto>? replay =
                await ReplayAsync<PortalPaymentNotificationDto>(
                    principal!, OpNotifyPayment,
                    PortalResourceKind.PaymentNotification,
                    command.ClientId, null, null, scope, fingerprint,
                    corr, now,
                    reference => _store.GetPaymentNotificationAsync(
                        principal!.TenantKey, command.ClientId.Trim(),
                        reference, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            if (replay != null) return replay;

            // إشعار تحقق فقط: الحالة معلّقة ولا رصيد يتغير.
            var dto = new PortalPaymentNotificationDto
            {
                NotificationId = NewId("PAY"),
                Amount = command.Amount,
                Currency = command.Currency.Trim().ToUpperInvariant(),
                PaidOn = command.PaidOn.Date,
                Method = command.Method.Trim(),
                Reference = string.IsNullOrWhiteSpace(command.Reference)
                    ? null
                    : command.Reference.Trim(),
                Status = PortalPaymentNotificationStatus
                    .PendingVerification,
                CreatedAtUtc = now
            };
            return await CommitAsync(
                principal!, OpNotifyPayment,
                PortalResourceKind.PaymentNotification,
                command.ClientId, null, null, dto.NotificationId,
                scope, fingerprint, corr, now,
                new PortalWriteBatch
                {
                    PaymentNotification = dto,
                    PaymentClientId = command.ClientId.Trim()
                }, dto, cancellationToken).ConfigureAwait(false);
        }

        public async Task<PortalResult<PortalMaintenanceRequestDto>>
            SubmitMaintenanceRequestAsync(
                PortalPrincipal? principal,
                SubmitMaintenanceRequestCommand? command,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(command?.CorrelationId);
            DateTime now = NowUtc();
            PortalErrorCode gate = WriteGate(
                principal, command, PortalAction.Create,
                PortalResourceKind.MaintenanceRequest,
                UnionScope(principal, command?.UnionId,
                    command?.UnitId), now);
            if (gate != PortalErrorCode.None)
                return await Denied<PortalMaintenanceRequestDto>(
                    principal, OpSubmitMaintenance, PortalAction.Create,
                    PortalResourceKind.MaintenanceRequest, null,
                    command?.UnionId, command?.UnitId, null, gate, corr,
                    now, cancellationToken).ConfigureAwait(false);

            string fingerprint = PortalIdempotency.ComputeFingerprint(
                string.Join("|", OpSubmitMaintenance,
                    command!.UnionId.Trim(), command.UnitId.Trim(),
                    command.Title.Trim(), command.Description.Trim(),
                    ((int)command.Priority).ToString(
                        CultureInfo.InvariantCulture)));
            PortalIdempotencyScope scope = Scope(
                principal!, OpSubmitMaintenance,
                command.IdempotencyKey);
            PortalResult<PortalMaintenanceRequestDto>? replay =
                await ReplayAsync<PortalMaintenanceRequestDto>(
                    principal!, OpSubmitMaintenance,
                    PortalResourceKind.MaintenanceRequest, null,
                    command.UnionId, command.UnitId, scope, fingerprint,
                    corr, now,
                    reference => _store.GetMaintenanceRequestAsync(
                        principal!.TenantKey, command.UnionId.Trim(),
                        command.UnitId.Trim(), reference,
                        cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            if (replay != null) return replay;

            var dto = new PortalMaintenanceRequestDto
            {
                MaintenanceRequestId = NewId("MNT"),
                UnitId = command.UnitId.Trim(),
                Title = command.Title.Trim(),
                Description = command.Description.Trim(),
                Priority = command.Priority,
                Status = PortalMaintenanceStatus.Open,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ConcurrencyToken = "v1"
            };
            return await CommitAsync(
                principal!, OpSubmitMaintenance,
                PortalResourceKind.MaintenanceRequest, null,
                command.UnionId, command.UnitId,
                dto.MaintenanceRequestId, scope, fingerprint, corr, now,
                new PortalWriteBatch
                {
                    MaintenanceRequest = dto,
                    MaintenanceUnionId = command.UnionId.Trim()
                }, dto, cancellationToken).ConfigureAwait(false);
        }


        // ---------- تدقيق للمكتب ----------

        /// <summary>
        /// سجل التدقيق للمكتب وحده (إدارة وصول البوابة)،
        /// داخل شركته فقط. عميل أو عضو لا يرى تدقيقًا أبدًا.
        /// </summary>
        public async Task<PortalResult<
            IReadOnlyList<PortalAuditEntryDto>>> GetAuditTrailAsync(
                PortalPrincipal? principal, int take = 200,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            DateTime now = NowUtc();
            PortalAccessDecision decision = principal == null
                ? PortalAccessDecision.Deny(
                    PortalErrorCode.Unauthorized)
                : PortalAuthorization.Evaluate(
                    principal, PortalAction.Read,
                    PortalResourceKind.PortalAccess,
                    new PortalResourceScope
                    {
                        TenantKey = principal.TenantKey
                    }, now);
            if (!decision.Allowed)
                return await Denied<IReadOnlyList<PortalAuditEntryDto>>(
                    principal, OpAuditTrail, PortalAction.Read,
                    PortalResourceKind.PortalAccess, null, null, null,
                    null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalAuditEntryDto> entries = await _store
                .ListAuditAsync(
                    principal!.TenantKey,
                    Math.Clamp(take, 1, 1000), cancellationToken)
                .ConfigureAwait(false);
            await AuditAsync(principal, OpAuditTrail, PortalAction.Read,
                PortalResourceKind.PortalAccess, null, null, null,
                null, true, PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<IReadOnlyList<PortalAuditEntryDto>>
                .Ok(entries, corr);
        }

        /// <summary>
        /// تحقق سلسلة بصمات التدقيق: كل سطر يبصم سابقه
        /// وحقوله، فأي حذف أو تعديل يكسر السلسلة ظاهرًا.
        /// </summary>
        public static bool VerifyAuditChain(
            IReadOnlyList<PortalAuditEntryDto> entries)
        {
            if (entries == null) return false;
            string previous = string.Empty;
            long expectedSequence = -1;
            foreach (PortalAuditEntryDto entry in entries
                .OrderBy(e => e.Sequence))
            {
                if (expectedSequence >= 0
                    && entry.Sequence != expectedSequence)
                    return false;
                if (!string.Equals(entry.PreviousHash, previous,
                        StringComparison.Ordinal))
                    return false;
                if (!string.Equals(entry.Hash,
                        ComputeAuditHash(previous, entry),
                        StringComparison.Ordinal))
                    return false;
                previous = entry.Hash;
                expectedSequence = entry.Sequence + 1;
            }
            return true;
        }

        /// <summary>بصمة سطر تدقيق القياسية؛ المخزن يستعملها نفسها.</summary>
        public static string ComputeAuditHash(
            string previousHash, PortalAuditEntryDto entry)
        {
            string canonical = string.Join("|",
                previousHash ?? string.Empty,
                entry.Sequence.ToString(CultureInfo.InvariantCulture),
                entry.AtUtc.ToString(
                    "O", CultureInfo.InvariantCulture),
                entry.PrincipalId,
                ((int)entry.PrincipalKind).ToString(
                    CultureInfo.InvariantCulture),
                entry.Operation,
                ((int)entry.ResourceKind).ToString(
                    CultureInfo.InvariantCulture),
                ((int)entry.Action).ToString(
                    CultureInfo.InvariantCulture),
                entry.ClientId ?? string.Empty,
                entry.UnionId ?? string.Empty,
                entry.UnitId ?? string.Empty,
                entry.ResourceId ?? string.Empty,
                entry.Allowed ? "1" : "0",
                ((int)entry.ErrorCode).ToString(
                    CultureInfo.InvariantCulture),
                entry.IsIdempotentReplay ? "1" : "0",
                entry.CorrelationId);
            return PortalIdempotency.ComputeFingerprint(canonical);
        }

        // ---------- بوابات داخلية ----------

        private DateTime NowUtc()
        {
            DateTime now = _utcNow();
            return now.Kind == DateTimeKind.Utc
                ? now
                : DateTime.SpecifyKind(now, DateTimeKind.Utc);
        }

        private PortalAccessDecision Authorize(
            PortalPrincipal? principal, PortalAction action,
            PortalResourceKind kind, PortalResourceScope? scope,
            out DateTime now)
        {
            now = NowUtc();
            if (principal == null || scope == null)
                return PortalAccessDecision.Deny(
                    principal == null
                        ? PortalErrorCode.Unauthorized
                        : PortalErrorCode.NotFound);
            return PortalAuthorization.Evaluate(
                principal, action, kind, scope, now);
        }

        private static PortalErrorCode WriteGate(
            PortalPrincipal? principal, PortalCommand? command,
            PortalAction action, PortalResourceKind kind,
            PortalResourceScope? scope, DateTime now)
        {
            if (principal == null || !principal.IsSessionValidAt(now))
                return PortalErrorCode.Unauthorized;
            if (command == null || !command.Validate().IsValid)
                return PortalApiVersion.IsSupported(command?.ApiVersion)
                    ? PortalErrorCode.Validation
                    : PortalErrorCode.UnsupportedVersion;
            if (scope == null) return PortalErrorCode.NotFound;
            PortalAccessDecision decision = PortalAuthorization
                .Evaluate(principal, action, kind, scope, now);
            return decision.Allowed
                ? PortalErrorCode.None
                : decision.ErrorCode;
        }

        private async Task<PortalResult<T>?> ReplayAsync<T>(
            PortalPrincipal principal, string operation,
            PortalResourceKind kind, string? clientId,
            string? unionId, string? unitId,
            PortalIdempotencyScope scope, string fingerprint,
            string corr, DateTime now,
            Func<string, Task<T?>> loadByReference,
            CancellationToken cancellationToken,
            PortalAction action = PortalAction.Create)
            where T : class
        {
            PortalIdempotencyRecord? existing = await _store
                .FindIdempotencyAsync(scope, cancellationToken)
                .ConfigureAwait(false);
            PortalIdempotencyDecision decision = PortalIdempotency
                .Decide(existing, scope, fingerprint, now);
            switch (decision)
            {
                case PortalIdempotencyDecision.Execute:
                case PortalIdempotencyDecision.RetryAfterFailure:
                    return null;
                case PortalIdempotencyDecision.Replay:
                    T? value = existing?.ResultReference == null
                        ? null
                        : await loadByReference(
                            existing.ResultReference)
                            .ConfigureAwait(false);
                    if (value == null)
                        return await Denied<T>(
                            principal, operation, action,
                            kind, clientId, unionId, unitId,
                            existing?.ResultReference,
                            PortalErrorCode.Internal, corr, now,
                            cancellationToken, isReplay: true)
                            .ConfigureAwait(false);
                    await AuditAsync(principal, operation,
                        action, kind, clientId, unionId,
                        unitId, existing!.ResultReference, true,
                        PortalErrorCode.None, true, corr, now,
                        cancellationToken).ConfigureAwait(false);
                    return PortalResult<T>.Ok(value, corr, isReplay: true);
                case PortalIdempotencyDecision.WaitInProgress:
                    return await Denied<T>(
                        principal, operation, action, kind,
                        clientId, unionId, unitId,
                        existing?.ResultReference,
                        PortalErrorCode.InProgress, corr, now,
                        cancellationToken).ConfigureAwait(false);
                default:
                    return await Denied<T>(
                        principal, operation, action, kind,
                        clientId, unionId, unitId,
                        existing?.ResultReference,
                        PortalErrorCode.DuplicateRequest, corr, now,
                        cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<PortalResult<T>> CommitAsync<T>(
            PortalPrincipal principal, string operation,
            PortalResourceKind kind, string? clientId,
            string? unionId, string? unitId, string resourceId,
            PortalIdempotencyScope scope, string fingerprint,
            string corr, DateTime now, PortalWriteBatch batch, T dto,
            CancellationToken cancellationToken,
            PortalAction action = PortalAction.Create)
        {
            PortalWriteBatch full = batch with
            {
                Idempotency = new PortalIdempotencyRecord
                {
                    Scope = scope,
                    Fingerprint = fingerprint,
                    State = PortalIdempotencyState.Completed,
                    ResultReference = resourceId,
                    CreatedAtUtc = now,
                    CompletedAtUtc = now,
                    ExpiresAtUtc = PortalIdempotency.ExpiryFrom(now)
                },
                Audit = Append(
                    principal, operation, action, kind,
                    clientId, unionId, unitId, resourceId, true,
                    PortalErrorCode.None, false, corr, now)
            };
            try
            {
                await _store.CommitWriteAsync(full, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (PortalStoreConflictException)
            {
                // تنفيذ متزامن بالمفتاح نفسه سبقنا: لا سجل
                // ثانٍ، والعميل يعيد الإرسال فيستلم الإعادة.
                return await Denied<T>(
                    principal, operation, action, kind,
                    clientId, unionId, unitId, resourceId,
                    PortalErrorCode.InProgress, corr, now,
                    cancellationToken).ConfigureAwait(false);
            }
            return PortalResult<T>.Ok(dto, corr);
        }

        private async Task<PortalResult<T>> Denied<T>(
            PortalPrincipal? principal, string operation,
            PortalAction action, PortalResourceKind kind,
            string? clientId, string? unionId, string? unitId,
            string? resourceId, PortalErrorCode code, string corr,
            DateTime now, CancellationToken cancellationToken,
            bool isReplay = false)
        {
            // الرفض نفسه يُدقَّق متى عُرفت شركة الفاعل؛ طلب
            // بلا هوية أصلًا لا شركة له فلا سطر يُنسب لغيره.
            if (principal != null
                && !string.IsNullOrWhiteSpace(principal.TenantKey)
                && !string.IsNullOrWhiteSpace(principal.PrincipalId))
            {
                await AuditAsync(principal, operation, action, kind,
                    clientId, unionId, unitId, resourceId, false, code,
                    isReplay, corr, now, cancellationToken)
                    .ConfigureAwait(false);
            }
            return PortalResult<T>.Fail(code, corr);
        }

        private Task AuditAsync(
            PortalPrincipal principal, string operation,
            PortalAction action, PortalResourceKind kind,
            string? clientId, string? unionId, string? unitId,
            string? resourceId, bool allowed, PortalErrorCode code,
            bool isReplay, string corr, DateTime now,
            CancellationToken cancellationToken) =>
            _store.AppendAuditAsync(
                Append(principal, operation, action, kind, clientId,
                    unionId, unitId, resourceId, allowed, code,
                    isReplay, corr, now),
                cancellationToken);

        private static PortalAuditAppend Append(
            PortalPrincipal principal, string operation,
            PortalAction action, PortalResourceKind kind,
            string? clientId, string? unionId, string? unitId,
            string? resourceId, bool allowed, PortalErrorCode code,
            bool isReplay, string corr, DateTime now) => new()
            {
                TenantKey = principal.TenantKey.Trim(),
                AtUtc = now,
                PrincipalId = principal.PrincipalId.Trim(),
                PrincipalKind = principal.Kind,
                Operation = operation,
                ResourceKind = kind,
                Action = action,
                ClientId = TrimOrNull(clientId),
                UnionId = TrimOrNull(unionId),
                UnitId = TrimOrNull(unitId),
                ResourceId = TrimOrNull(resourceId),
                Allowed = allowed,
                ErrorCode = code,
                IsIdempotentReplay = isReplay,
                CorrelationId = corr
            };

        private static PortalResourceScope? ClientScope(
            PortalPrincipal? principal, string? clientId) =>
            principal == null || string.IsNullOrWhiteSpace(clientId)
                ? null
                : new PortalResourceScope
                {
                    TenantKey = principal.TenantKey,
                    ClientId = clientId.Trim()
                };

        private static PortalResourceScope? UnionOnlyScope(
            PortalPrincipal? principal, string? unionId) =>
            principal == null || string.IsNullOrWhiteSpace(unionId)
                ? null
                : new PortalResourceScope
                {
                    TenantKey = principal.TenantKey,
                    UnionId = unionId.Trim()
                };

        private static PortalResourceScope? UnionScope(
            PortalPrincipal? principal, string? unionId,
            string? unitId) =>
            principal == null || string.IsNullOrWhiteSpace(unionId)
                || string.IsNullOrWhiteSpace(unitId)
                ? null
                : new PortalResourceScope
                {
                    TenantKey = principal.TenantKey,
                    UnionId = unionId.Trim(),
                    UnitId = unitId.Trim()
                };

        private static PortalIdempotencyScope Scope(
            PortalPrincipal principal, string operation, string key) =>
            new()
            {
                TenantKey = principal.TenantKey.Trim(),
                PrincipalId = principal.PrincipalId.Trim(),
                Operation = operation,
                Key = key.Trim()
            };

        private static PortalPageResult<T> Page<T>(
            IReadOnlyList<T> items, PortalPageRequest? page)
        {
            PortalPageRequest normalized =
                (page ?? new PortalPageRequest(1, 50)).Normalized();
            List<T> slice = items
                .Skip(normalized.Skip)
                .Take(normalized.PageSize)
                .ToList();
            return new PortalPageResult<T>(
                slice, items.Count, normalized.Page,
                normalized.PageSize);
        }

        private static string Corr(string? correlationId) =>
            string.IsNullOrWhiteSpace(correlationId)
                ? Guid.NewGuid().ToString("N")
                : correlationId.Trim();

        private static string NewId(string prefix) =>
            prefix + "-" + Guid.NewGuid().ToString("N")[..24];

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static bool Same(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.Ordinal);
    }
}
