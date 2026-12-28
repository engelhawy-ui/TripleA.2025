// خطة 4 — مهمتا 76 و77 (موجة ثانية): إعلانات/اجتماعات/
// قرارات/تصويت الاتحاد واستبدال تذكرة المستند، جزء من
// PortalApiService نفسها بصلاحياتها وتدقيقها وعدم تكرارها.
using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>
    /// نتيجة تحقق تصويت من خدمة الحوكمة التشغيلية: خطأ ثابت
    /// أو قرار جاهز ومعرّفا البطاقة الرقميان. الأهلية وإغلاق
    /// التصويت ورمز النسخة وسبق التصويت كلها تُحسم هناك من
    /// جداول الاتحاد نفسها، لا من ادعاء الطالب.
    /// </summary>
    public sealed record PortalVoteValidation
    {
        public PortalErrorCode ErrorCode { get; init; } =
            PortalErrorCode.NotFound;
        public PortalResolutionDto? Resolution { get; init; }
        public long ResolutionNumericId { get; init; }
        public long UnitNumericId { get; init; }
        public bool IsValid => ErrorCode == PortalErrorCode.None
            && Resolution != null;
    }

    /// <summary>
    /// حوكمة الاتحاد التشغيلية كما يقرأها المكتب من جداوله:
    /// اجتماعات وقرارات مطروحة وتحقق تصويت. البوابة لا تقرأ
    /// جداول الاتحاد بنفسها.
    /// </summary>
    public interface IPortalUnionGovernanceService
    {
        Task<IReadOnlyList<PortalMeetingDto>> ListMeetingsAsync(
            string tenantKey, string unionId,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<PortalResolutionDto>>
            ListResolutionsAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default);

        Task<PortalResolutionDto?> GetResolutionAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId,
            CancellationToken cancellationToken = default);

        Task<PortalVoteValidation> ValidateVoteAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId, string concurrencyToken,
            DateTime nowUtc,
            CancellationToken cancellationToken = default);
    }

    /// <summary>حوكمة فارغة صريحة حتى يربط المكتب خدمته.</summary>
    public sealed class EmptyPortalUnionGovernanceService
        : IPortalUnionGovernanceService
    {
        public Task<IReadOnlyList<PortalMeetingDto>> ListMeetingsAsync(
            string tenantKey, string unionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PortalMeetingDto>>(
                Array.Empty<PortalMeetingDto>());

        public Task<IReadOnlyList<PortalResolutionDto>>
            ListResolutionsAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PortalResolutionDto>>(
                Array.Empty<PortalResolutionDto>());

        public Task<PortalResolutionDto?> GetResolutionAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PortalResolutionDto?>(null);

        public Task<PortalVoteValidation> ValidateVoteAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId, string concurrencyToken,
            DateTime nowUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PortalVoteValidation());
    }

    /// <summary>
    /// مخزن تذاكر تنزيل المستندات: التذكرة الخام لا تُحفظ،
    /// بصمتها فقط مربوطة بالشركة والفاعل والمستند ومدة قصيرة،
    /// والاستبدال يستهلكها مرة واحدة ذريًا.
    /// </summary>
    public interface IPortalDocumentTicketStore
    {
        void Issue(
            string ticket, string tenantKey, string principalId,
            string documentId, DateTime expiresAtUtc);

        /// <summary>يستهلك التذكرة إن صحّت ولم تنتهِ، وإلا null.</summary>
        PortalDocumentTicketClaim? Consume(
            string ticket, string tenantKey, string principalId,
            DateTime nowUtc);
    }

    /// <summary>مطالبة تذكرة مستهلكة: مستندها وحده.</summary>
    public sealed record PortalDocumentTicketClaim(string DocumentId);

    /// <summary>
    /// تذاكر في ذاكرة عملية المضيف ببصمات SHA-256؛ إعادة
    /// تشغيل المضيف تبطل التذاكر المعلّقة (خمس دقائق) ولا
    /// تبطل المستندات ولا المنح.
    /// </summary>
    public sealed class InMemoryPortalDocumentTicketStore
        : IPortalDocumentTicketStore
    {
        private sealed record Entry(
            string TenantKey, string PrincipalId, string DocumentId,
            DateTime ExpiresAtUtc);

        private readonly object _sync = new();
        private readonly Dictionary<string, Entry> _entries =
            new(StringComparer.Ordinal);

        private static string Hash(string ticket) =>
            PortalIdempotency.ComputeFingerprint(ticket.Trim());

        public void Issue(
            string ticket, string tenantKey, string principalId,
            string documentId, DateTime expiresAtUtc)
        {
            if (string.IsNullOrWhiteSpace(ticket)) return;
            lock (_sync)
            {
                _entries[Hash(ticket)] = new Entry(
                    tenantKey.Trim(), principalId.Trim(),
                    documentId.Trim(), expiresAtUtc);
            }
        }

        public PortalDocumentTicketClaim? Consume(
            string ticket, string tenantKey, string principalId,
            DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(ticket)) return null;
            lock (_sync)
            {
                string hash = Hash(ticket);
                if (!_entries.TryGetValue(hash, out Entry? entry))
                    return null;
                // الاستهلاك قبل أي فحص لاحق: تذكرة قُدّمت مرة
                // لا تُقدَّم ثانية ولو رُفضت لانتهائها.
                _entries.Remove(hash);
                if (entry.ExpiresAtUtc <= nowUtc
                    || !string.Equals(entry.TenantKey,
                        tenantKey.Trim(), StringComparison.Ordinal)
                    || !string.Equals(entry.PrincipalId,
                        principalId.Trim(), StringComparison.Ordinal))
                    return null;
                return new PortalDocumentTicketClaim(entry.DocumentId);
            }
        }
    }

    /// <summary>
    /// مستند جاهز للبث عند المضيف بعد استبدال التذكرة وإعادة
    /// فحص الصلاحية: مفتاح التخزين داخلي ولا يخرج في الرد.
    /// </summary>
    public sealed record PortalDocumentDownload(
        PortalDocumentDto Document, string StorageKey);

    public sealed partial class PortalApiService
    {
        /// <summary>إعلانات اتحاد العضو وحده، غير المنتهية فقط.</summary>
        public async Task<PortalResult<
            PortalPageResult<PortalAnnouncementDto>>>
            ListAnnouncementsAsync(
                PortalPrincipal? principal, string? unionId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            // الإعلان على مستوى الاتحاد: وحدة وهمية لا تُشترط،
            // والنطاق اتحاد الفاعل وحده كما في مصفوفة الصلاحيات.
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.UnionAnnouncement,
                UnionOnlyScope(principal, unionId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalAnnouncementDto>>(
                    principal, OpUnionAnnouncements, PortalAction.Read,
                    PortalResourceKind.UnionAnnouncement, null,
                    unionId, null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalAnnouncementDto> announcements =
                await _store.ListAnnouncementsAsync(
                    principal!.TenantKey, unionId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            List<PortalAnnouncementDto> visible = announcements
                .Where(a => a.PublishedAtUtc <= now
                    && (a.ExpiresAtUtc == null
                        || a.ExpiresAtUtc.Value > now))
                .OrderByDescending(a => a.PublishedAtUtc)
                .ToList();
            await AuditAsync(principal, OpUnionAnnouncements,
                PortalAction.Read,
                PortalResourceKind.UnionAnnouncement, null, unionId,
                null, null, true, PortalErrorCode.None, false, corr,
                now, cancellationToken).ConfigureAwait(false);
            return PortalResult<
                PortalPageResult<PortalAnnouncementDto>>.Ok(
                Page(visible, page), corr);
        }

        /// <summary>اجتماعات اتحاد العضو المعلنة من جداول الاتحاد.</summary>
        public async Task<PortalResult<
            PortalPageResult<PortalMeetingDto>>> ListMeetingsAsync(
                PortalPrincipal? principal, string? unionId,
                PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.UnionMeeting,
                UnionOnlyScope(principal, unionId), out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalMeetingDto>>(
                    principal, OpUnionMeetings, PortalAction.Read,
                    PortalResourceKind.UnionMeeting, null, unionId,
                    null, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalMeetingDto> meetings =
                await _governance.ListMeetingsAsync(
                    principal!.TenantKey, unionId!.Trim(),
                    cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpUnionMeetings,
                PortalAction.Read, PortalResourceKind.UnionMeeting,
                null, unionId, null, null, true,
                PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalPageResult<PortalMeetingDto>>
                .Ok(Page(meetings
                    .OrderBy(m => m.StartsAtUtc).ToList(), page), corr);
        }

        /// <summary>
        /// قرارات مطروحة لاتحاد العضو مع علم تصويت وحدته وحدها،
        /// بلا كشف أصوات وحدات أخرى.
        /// </summary>
        public async Task<PortalResult<
            PortalPageResult<PortalResolutionDto>>>
            ListResolutionsAsync(
                PortalPrincipal? principal, string? unionId,
                string? unitId, PortalPageRequest? page = null,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            PortalAccessDecision decision = Authorize(
                principal, PortalAction.Read,
                PortalResourceKind.UnionResolution,
                UnionScope(principal, unionId, unitId),
                out DateTime now);
            if (!decision.Allowed)
                return await Denied<
                    PortalPageResult<PortalResolutionDto>>(
                    principal, OpUnionResolutions, PortalAction.Read,
                    PortalResourceKind.UnionResolution, null, unionId,
                    unitId, null, decision.ErrorCode, corr, now,
                    cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PortalResolutionDto> resolutions =
                await _governance.ListResolutionsAsync(
                    principal!.TenantKey, unionId!.Trim(),
                    unitId!.Trim(), cancellationToken)
                .ConfigureAwait(false);
            await AuditAsync(principal, OpUnionResolutions,
                PortalAction.Read,
                PortalResourceKind.UnionResolution, null, unionId,
                unitId, null, true, PortalErrorCode.None, false,
                corr, now, cancellationToken).ConfigureAwait(false);
            return PortalResult<
                PortalPageResult<PortalResolutionDto>>.Ok(
                Page(resolutions
                    .OrderBy(r => r.VotingClosesAtUtc).ToList(), page),
                corr);
        }

        /// <summary>
        /// استبدال تذكرة تنزيل بالملف نفسه عند المضيف: التذكرة
        /// تُستهلك مرة واحدة، والصلاحية ونطاق المستند وانتهاؤه
        /// تُعاد فحصها لحظة الاستبدال لا لحظة الإصدار وحدها،
        /// فمن سُحبت منحته بينهما لا يستلم الملف.
        /// </summary>
        public async Task<PortalResult<PortalDocumentDownload>>
            RedeemDocumentTicketAsync(
                PortalPrincipal? principal, string? ticket,
                string? correlationId = null,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(correlationId);
            DateTime now = NowUtc();
            if (principal == null || !principal.IsSessionValidAt(now)
                || string.IsNullOrWhiteSpace(ticket))
                return await Denied<PortalDocumentDownload>(
                    principal, OpDocumentRedeem, PortalAction.Download,
                    PortalResourceKind.ClientDocument, null, null, null,
                    null,
                    principal == null
                        || !principal.IsSessionValidAt(now)
                        ? PortalErrorCode.Unauthorized
                        : PortalErrorCode.NotFound,
                    corr, now, cancellationToken).ConfigureAwait(false);
            PortalDocumentTicketClaim? claim = _tickets.Consume(
                ticket, principal.TenantKey, principal.PrincipalId,
                now);
            if (claim == null)
                return await Denied<PortalDocumentDownload>(
                    principal, OpDocumentRedeem, PortalAction.Download,
                    PortalResourceKind.ClientDocument, null, null, null,
                    null, PortalErrorCode.NotFound, corr, now,
                    cancellationToken).ConfigureAwait(false);
            PortalStoredDocument? stored = await _store
                .GetDocumentAsync(
                    principal.TenantKey, claim.DocumentId,
                    cancellationToken).ConfigureAwait(false);
            if (stored == null
                || string.IsNullOrWhiteSpace(stored.StorageKey)
                || (stored.Document.ExpiresAtUtc != null
                    && stored.Document.ExpiresAtUtc.Value <= now))
                return await Denied<PortalDocumentDownload>(
                    principal, OpDocumentRedeem, PortalAction.Download,
                    PortalResourceKind.ClientDocument,
                    stored?.ClientId, null, null, claim.DocumentId,
                    PortalErrorCode.NotFound, corr, now,
                    cancellationToken).ConfigureAwait(false);
            PortalAccessDecision decision = PortalAuthorization
                .Evaluate(
                    principal, PortalAction.Download,
                    PortalResourceKind.ClientDocument,
                    new PortalResourceScope
                    {
                        TenantKey = stored.TenantKey,
                        ClientId = stored.ClientId
                    }, now);
            if (!decision.Allowed)
                return await Denied<PortalDocumentDownload>(
                    principal, OpDocumentRedeem, PortalAction.Download,
                    PortalResourceKind.ClientDocument, stored.ClientId,
                    null, null, claim.DocumentId, decision.ErrorCode,
                    corr, now, cancellationToken).ConfigureAwait(false);
            await AuditAsync(principal, OpDocumentRedeem,
                PortalAction.Download,
                PortalResourceKind.ClientDocument, stored.ClientId,
                null, null, stored.Document.DocumentId, true,
                PortalErrorCode.None, false, corr, now,
                cancellationToken).ConfigureAwait(false);
            return PortalResult<PortalDocumentDownload>.Ok(
                new PortalDocumentDownload(
                    stored.Document, stored.StorageKey), corr);
        }

        /// <summary>
        /// تصويت وحدة العضو نفسه على قرار مطروح: صلاحية CastVote
        /// ونطاق الوحدة أولًا، ثم تحقق الحوكمة التشغيلية
        /// (أهلية، إغلاق، رمز نسخة، سبق تصويت)، ثم بطاقة وعدم
        /// تكرار وتدقيق في معاملة مخزن واحدة. إعادة الإرسال
        /// بالمفتاح نفسه تعيد القرار بعلم «صوّتت الوحدة» ولا
        /// تنشئ بطاقة ثانية؛ والمكتب لا يصوّت نيابة أبدًا.
        /// </summary>
        public async Task<PortalResult<PortalResolutionDto>>
            CastUnionVoteAsync(
                PortalPrincipal? principal,
                CastUnionVoteCommand? command,
                CancellationToken cancellationToken = default)
        {
            string corr = Corr(command?.CorrelationId);
            DateTime now = NowUtc();
            PortalErrorCode gate = WriteGate(
                principal, command, PortalAction.Vote,
                PortalResourceKind.UnionResolution,
                UnionScope(principal, command?.UnionId,
                    command?.UnitId), now);
            if (gate != PortalErrorCode.None)
                return await Denied<PortalResolutionDto>(
                    principal, OpCastVote, PortalAction.Vote,
                    PortalResourceKind.UnionResolution, null,
                    command?.UnionId, command?.UnitId,
                    command?.ResolutionId, gate, corr, now,
                    cancellationToken).ConfigureAwait(false);

            string fingerprint = PortalIdempotency.ComputeFingerprint(
                string.Join("|", OpCastVote,
                    command!.UnionId.Trim(), command.UnitId.Trim(),
                    command.ResolutionId.Trim(),
                    ((int)command.Choice).ToString(
                        CultureInfo.InvariantCulture),
                    command.ConcurrencyToken.Trim()));
            PortalIdempotencyScope scope = Scope(
                principal!, OpCastVote, command.IdempotencyKey);
            PortalResult<PortalResolutionDto>? replay =
                await ReplayAsync<PortalResolutionDto>(
                    principal!, OpCastVote,
                    PortalResourceKind.UnionResolution, null,
                    command.UnionId, command.UnitId, scope,
                    fingerprint, corr, now,
                    async reference =>
                    {
                        PortalResolutionDto? resolution =
                            await _governance.GetResolutionAsync(
                                principal!.TenantKey,
                                command.UnionId.Trim(),
                                command.UnitId.Trim(), reference,
                                cancellationToken)
                                .ConfigureAwait(false);
                        return resolution == null
                            ? null
                            : resolution with
                            {
                                UnitHasVoted = true
                            };
                    },
                    cancellationToken, PortalAction.Vote)
                    .ConfigureAwait(false);
            if (replay != null) return replay;

            PortalVoteValidation validation = await _governance
                .ValidateVoteAsync(
                    principal!.TenantKey, command.UnionId.Trim(),
                    command.UnitId.Trim(),
                    command.ResolutionId.Trim(),
                    command.ConcurrencyToken.Trim(), now,
                    cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid)
                return await Denied<PortalResolutionDto>(
                    principal, OpCastVote, PortalAction.Vote,
                    PortalResourceKind.UnionResolution, null,
                    command.UnionId, command.UnitId,
                    command.ResolutionId, validation.ErrorCode, corr,
                    now, cancellationToken).ConfigureAwait(false);

            PortalResolutionDto dto = validation.Resolution! with
            {
                UnitHasVoted = true
            };
            return await CommitAsync(
                principal!, OpCastVote,
                PortalResourceKind.UnionResolution, null,
                command.UnionId, command.UnitId, dto.ResolutionId,
                scope, fingerprint, corr, now,
                new PortalWriteBatch
                {
                    UnionVote = new PortalUnionVoteWrite(
                        validation.ResolutionNumericId,
                        validation.UnitNumericId, command.Choice)
                }, dto, cancellationToken, PortalAction.Vote)
                .ConfigureAwait(false);
        }

    }
}
