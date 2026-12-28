// PortalHostSkeleton.cs
// [خطة 4 — موجة 4] مضيف API داخلي هيكلي بلا شبكة: ينفّذ عقود
// البوابة (PortalContracts) فعليًا في الذاكرة — جلسة وصلاحيات
// ونطاقات وعدم تكرار وحدّ معدل — حتى يُختبر السلوك كاملًا قبل
// أي خادم HTTP أو قاعدة بيانات أو مصادقة حقيقية.
//
// حدود هذه الموجة صريحة:
// - لا شبكة ولا HTTP ولا رموز ولا كلمات مرور: المضيف المستقبلي
//   يتحقق من الهوية ثم يبني PortalPrincipal ويمرره صراحة،
//   وهنا تُفحص صلاحية الجلسة زمنيًا ورقم إلغائها فقط.
// - التخزين في الذاكرة فقط (PortalInMemoryStore): بذور صريحة
//   للقراءة وسجلات تنشأ من الأوامر، وتضيع كلها بإغلاق العملية.
//   لا ملف ولا قاعدة ولا حالة عالمية مشتركة بين المضيفين.
// - الصلاحية تُفحص دائمًا قبل إعادة نتيجة عدم التكرار، فمن
//   خُفّضت صلاحيته أو أُلغيت منحته لا يستلم نتيجة تنفيذ سابق.
// - إشعار الدفع يبقى «قيد التحقق» ولا يغيّر رصيدًا، والتصويت
//   فعل العضو لوحدته فقط، والمكتب لا ينتحل فعلًا شخصيًا أبدًا.
// - استثناءات المعالجات لا تعبر الحدود: تُردّ Internal برسالة
//   عربية عامة، ويُعلَّم سجل عدم التكرار فاشلًا فيجوز إعادة
//   الإرسال بالمفتاح نفسه بعد إصلاح السبب.
using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>
    /// مخزن البوابة في الذاكرة: بذور قراءة يزرعها المضيف
    /// المستقبلي من قاعدته، وسجلات تنشأ من أوامر البوابة.
    /// كل سجل مربوط بشركته ونطاقه (عميل، أو اتحاد ووحدة) كما
    /// يعرفه المضيف، لا كما يدّعيه الطالب في طلبه. آمن للخيوط.
    /// </summary>
    public sealed class PortalInMemoryStore
    {
        private sealed record Stored<T>(
            string TenantKey, string? ClientId, string? UnionId,
            string? UnitId, T Dto);

        private sealed record StoredMaintenance(
            string TenantKey, string UnionId,
            PortalMaintenanceRequestDto Dto, int Version);

        internal enum VoteOutcome
        {
            Cast,
            ResolutionNotFound,
            UnitNotFound,
            TokenConflict,
            VotingClosed,
            AlreadyVoted
        }

        internal enum MaintenanceUpdateOutcome
        {
            Updated,
            NotFound,
            TokenConflict
        }

        private readonly object _sync = new();
        private readonly Dictionary<string, Stored<PortalClientHomeDto>>
            _clientHomes = new(StringComparer.Ordinal);
        private readonly List<Stored<PortalStatementLineDto>>
            _statementLines = new();
        private readonly List<Stored<PortalDueItemDto>> _dueItems = new();
        private readonly Dictionary<string, Stored<PortalDocumentDto>>
            _documents = new(StringComparer.Ordinal);
        private readonly List<Stored<PortalClientRequestDto>>
            _clientRequests = new();
        private readonly List<Stored<PortalPaymentNotificationDto>>
            _paymentNotifications = new();
        private readonly Dictionary<string, Stored<PortalUnionHomeDto>>
            _unionHomes = new(StringComparer.Ordinal);
        private readonly List<Stored<PortalUnitClaimDto>>
            _unitClaims = new();
        private readonly List<Stored<PortalUnionReceiptDto>>
            _unitReceipts = new();
        private readonly List<Stored<PortalAnnouncementDto>>
            _announcements = new();
        private readonly List<Stored<PortalMeetingDto>> _meetings = new();
        private readonly Dictionary<string, Stored<PortalResolutionDto>>
            _resolutions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StoredMaintenance>
            _maintenance = new(StringComparer.Ordinal);
        private readonly HashSet<string> _votes =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _revocationVersions =
            new(StringComparer.Ordinal);

        private int _clientRequestSequence;
        private int _paymentSequence;
        private int _maintenanceSequence;

        // ---------- عدّادات للتشخيص والاختبار ----------

        public int ClientRequestCount
        {
            get { lock (_sync) return _clientRequests.Count; }
        }

        public int PaymentNotificationCount
        {
            get { lock (_sync) return _paymentNotifications.Count; }
        }

        public int MaintenanceRequestCount
        {
            get { lock (_sync) return _maintenance.Count; }
        }

        public int VoteCount
        {
            get { lock (_sync) return _votes.Count; }
        }

        // ---------- بذور القراءة ----------

        public void SeedClientHome(
            string tenantKey, PortalClientHomeDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            RequireSeed(dto.ClientId, nameof(dto.ClientId));
            lock (_sync)
            {
                _clientHomes[Key(tenantKey, dto.ClientId)] =
                    new Stored<PortalClientHomeDto>(
                        tenantKey.Trim(), dto.ClientId.Trim(),
                        null, null, dto);
            }
        }

        public void SeedStatementLine(
            string tenantKey, string clientId,
            PortalStatementLineDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(clientId, nameof(clientId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _statementLines.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.ClientId, clientId)
                    && Same(s.Dto.LineId, dto.LineId));
                _statementLines.Add(new Stored<PortalStatementLineDto>(
                    tenantKey.Trim(), clientId.Trim(), null, null, dto));
            }
        }

        public void SeedDueItem(
            string tenantKey, string clientId, PortalDueItemDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(clientId, nameof(clientId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _dueItems.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.ClientId, clientId)
                    && Same(s.Dto.DueItemId, dto.DueItemId));
                _dueItems.Add(new Stored<PortalDueItemDto>(
                    tenantKey.Trim(), clientId.Trim(), null, null, dto));
            }
        }

        public void SeedDocument(
            string tenantKey, string clientId, PortalDocumentDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(clientId, nameof(clientId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            RequireSeed(dto.DocumentId, nameof(dto.DocumentId));
            lock (_sync)
            {
                _documents[Key(tenantKey, dto.DocumentId)] =
                    new Stored<PortalDocumentDto>(
                        tenantKey.Trim(), clientId.Trim(),
                        null, null, dto);
            }
        }

        public void SeedClientRequest(
            string tenantKey, string clientId,
            PortalClientRequestDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(clientId, nameof(clientId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                PortalClientRequestDto stored =
                    string.IsNullOrWhiteSpace(dto.RequestId)
                        ? dto with
                        {
                            RequestId = NextId(
                                "REQ", ref _clientRequestSequence)
                        }
                        : dto;
                _clientRequests.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.Dto.RequestId, stored.RequestId));
                _clientRequests.Add(
                    new Stored<PortalClientRequestDto>(
                        tenantKey.Trim(), clientId.Trim(),
                        null, null, stored));
            }
        }

        public void SeedPaymentNotification(
            string tenantKey, string clientId,
            PortalPaymentNotificationDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(clientId, nameof(clientId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                PortalPaymentNotificationDto stored =
                    string.IsNullOrWhiteSpace(dto.NotificationId)
                        ? dto with
                        {
                            NotificationId = NextId(
                                "PAY", ref _paymentSequence)
                        }
                        : dto;
                _paymentNotifications.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.Dto.NotificationId,
                        stored.NotificationId));
                _paymentNotifications.Add(
                    new Stored<PortalPaymentNotificationDto>(
                        tenantKey.Trim(), clientId.Trim(),
                        null, null, stored));
            }
        }

        public void SeedUnionHome(
            string tenantKey, PortalUnionHomeDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            RequireSeed(dto.UnionId, nameof(dto.UnionId));
            RequireSeed(dto.UnitId, nameof(dto.UnitId));
            lock (_sync)
            {
                _unionHomes[Key(tenantKey, dto.UnionId, dto.UnitId)] =
                    new Stored<PortalUnionHomeDto>(
                        tenantKey.Trim(), null, dto.UnionId.Trim(),
                        dto.UnitId.Trim(), dto);
            }
        }

        public void SeedUnitClaim(
            string tenantKey, string unionId, string unitId,
            PortalUnitClaimDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            RequireSeed(unitId, nameof(unitId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _unitClaims.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.UnionId, unionId)
                    && Same(s.UnitId, unitId)
                    && Same(s.Dto.ClaimId, dto.ClaimId));
                _unitClaims.Add(new Stored<PortalUnitClaimDto>(
                    tenantKey.Trim(), null, unionId.Trim(),
                    unitId.Trim(), dto));
            }
        }

        public void SeedUnitReceipt(
            string tenantKey, string unionId, string unitId,
            PortalUnionReceiptDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            RequireSeed(unitId, nameof(unitId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _unitReceipts.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.UnionId, unionId)
                    && Same(s.UnitId, unitId)
                    && Same(s.Dto.ReceiptId, dto.ReceiptId));
                _unitReceipts.Add(new Stored<PortalUnionReceiptDto>(
                    tenantKey.Trim(), null, unionId.Trim(),
                    unitId.Trim(), dto));
            }
        }

        public void SeedAnnouncement(
            string tenantKey, string unionId,
            PortalAnnouncementDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _announcements.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.UnionId, unionId)
                    && Same(s.Dto.AnnouncementId, dto.AnnouncementId));
                _announcements.Add(new Stored<PortalAnnouncementDto>(
                    tenantKey.Trim(), null, unionId.Trim(), null, dto));
            }
        }

        public void SeedMeeting(
            string tenantKey, string unionId, PortalMeetingDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            lock (_sync)
            {
                _meetings.RemoveAll(s =>
                    Same(s.TenantKey, tenantKey)
                    && Same(s.UnionId, unionId)
                    && Same(s.Dto.MeetingId, dto.MeetingId));
                _meetings.Add(new Stored<PortalMeetingDto>(
                    tenantKey.Trim(), null, unionId.Trim(), null, dto));
            }
        }

        /// <summary>
        /// زرع قرار مطروح للتصويت. علم «صوّتت الوحدة» في
        /// البذرة يُتجاهل: المضيف يحسبه لكل وحدة من أصواتها.
        /// </summary>
        public void SeedResolution(
            string tenantKey, string unionId, PortalResolutionDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            RequireSeed(dto.ResolutionId, nameof(dto.ResolutionId));
            lock (_sync)
            {
                _resolutions[Key(tenantKey, unionId, dto.ResolutionId)] =
                    new Stored<PortalResolutionDto>(
                        tenantKey.Trim(), null, unionId.Trim(), null,
                        dto with { UnitHasVoted = false });
            }
        }

        /// <summary>
        /// زرع طلب صيانة قائم. رمز النسخة يُطبَّع إلى vN حتى
        /// يزيد واحدًا مع كل تحديث ناجح بلا التباس.
        /// </summary>
        public void SeedMaintenanceRequest(
            string tenantKey, string unionId,
            PortalMaintenanceRequestDto dto)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(unionId, nameof(unionId));
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            RequireSeed(dto.UnitId, nameof(dto.UnitId));
            lock (_sync)
            {
                int version = ParseVersion(dto.ConcurrencyToken);
                PortalMaintenanceRequestDto stored = dto with
                {
                    MaintenanceRequestId =
                        string.IsNullOrWhiteSpace(
                            dto.MaintenanceRequestId)
                            ? NextId("MNT", ref _maintenanceSequence)
                            : dto.MaintenanceRequestId.Trim(),
                    ConcurrencyToken = "v" + version.ToString(
                        CultureInfo.InvariantCulture)
                };
                _maintenance[Key(tenantKey,
                    stored.MaintenanceRequestId)] =
                    new StoredMaintenance(
                        tenantKey.Trim(), unionId.Trim(),
                        stored, version);
            }
        }

        /// <summary>
        /// رقم إلغاء جلسات فاعل الحالي: أي جلسة برقم مختلف
        /// تُرفض. بلا ضبط هنا تُقبل الجلسة برقمها كما هي.
        /// </summary>
        public void SetRevocationVersion(
            string tenantKey, string principalId, int version)
        {
            RequireSeed(tenantKey, nameof(tenantKey));
            RequireSeed(principalId, nameof(principalId));
            lock (_sync)
            {
                _revocationVersions[Key(tenantKey, principalId)] =
                    version;
            }
        }

        // ---------- قراءة داخلية للمضيف ----------

        internal bool TryGetRevocationVersion(
            string tenantKey, string principalId, out int version)
        {
            lock (_sync)
            {
                return _revocationVersions.TryGetValue(
                    Key(tenantKey, principalId), out version);
            }
        }

        internal PortalClientHomeDto? GetClientHome(
            string tenantKey, string clientId)
        {
            lock (_sync)
            {
                return _clientHomes.TryGetValue(
                        Key(tenantKey, clientId), out var stored)
                    ? stored.Dto
                    : null;
            }
        }

        internal bool ClientExists(string tenantKey, string clientId) =>
            GetClientHome(tenantKey, clientId) != null;

        internal PortalUnionHomeDto? GetUnionHome(
            string tenantKey, string unionId, string unitId)
        {
            lock (_sync)
            {
                return _unionHomes.TryGetValue(
                        Key(tenantKey, unionId, unitId), out var stored)
                    ? stored.Dto
                    : null;
            }
        }

        internal bool UnionUnitExists(
            string tenantKey, string unionId, string unitId) =>
            GetUnionHome(tenantKey, unionId, unitId) != null;

        internal List<PortalStatementLineDto> ListStatementLines(
            string tenantKey, string clientId) =>
            Filter(_statementLines, tenantKey, clientId, null, null);

        internal List<PortalDueItemDto> ListDueItems(
            string tenantKey, string clientId) =>
            Filter(_dueItems, tenantKey, clientId, null, null);

        internal List<PortalDocumentDto> ListDocuments(
            string tenantKey, string clientId) =>
            FilterDocuments(tenantKey, clientId);

        internal bool TryGetDocument(
            string tenantKey, string documentId,
            out PortalDocumentDto? dto, out string? clientId)
        {
            lock (_sync)
            {
                if (_documents.TryGetValue(
                        Key(tenantKey, documentId), out var stored))
                {
                    dto = stored.Dto;
                    clientId = stored.ClientId;
                    return true;
                }
                dto = null;
                clientId = null;
                return false;
            }
        }

        internal List<PortalClientRequestDto> ListClientRequests(
            string tenantKey, string clientId) =>
            Filter(_clientRequests, tenantKey, clientId, null, null);

        internal List<PortalPaymentNotificationDto>
            ListPaymentNotifications(
                string tenantKey, string clientId) =>
            Filter(_paymentNotifications, tenantKey, clientId,
                null, null);

        internal List<PortalUnitClaimDto> ListUnitClaims(
            string tenantKey, string unionId, string unitId) =>
            Filter(_unitClaims, tenantKey, null, unionId, unitId);

        internal List<PortalUnionReceiptDto> ListUnitReceipts(
            string tenantKey, string unionId, string unitId) =>
            Filter(_unitReceipts, tenantKey, null, unionId, unitId);

        internal List<PortalAnnouncementDto> ListAnnouncements(
            string tenantKey, string unionId) =>
            Filter(_announcements, tenantKey, null, unionId, null);

        internal List<PortalMeetingDto> ListMeetings(
            string tenantKey, string unionId) =>
            Filter(_meetings, tenantKey, null, unionId, null);

        internal List<PortalResolutionDto> ListResolutions(
            string tenantKey, string unionId)
        {
            lock (_sync)
            {
                var result = new List<PortalResolutionDto>();
                foreach (Stored<PortalResolutionDto> stored
                    in _resolutions.Values)
                {
                    if (Same(stored.TenantKey, tenantKey)
                        && Same(stored.UnionId, unionId))
                        result.Add(stored.Dto);
                }
                return result;
            }
        }

        internal bool HasVoted(
            string tenantKey, string unionId, string resolutionId,
            string unitId)
        {
            lock (_sync)
            {
                return _votes.Contains(
                    Key(tenantKey, unionId, resolutionId, unitId));
            }
        }

        internal bool TryGetMaintenance(
            string tenantKey, string maintenanceRequestId,
            out PortalMaintenanceRequestDto? dto, out string? unionId)
        {
            lock (_sync)
            {
                if (_maintenance.TryGetValue(
                        Key(tenantKey, maintenanceRequestId),
                        out StoredMaintenance? stored))
                {
                    dto = stored.Dto;
                    unionId = stored.UnionId;
                    return true;
                }
                dto = null;
                unionId = null;
                return false;
            }
        }

        internal List<PortalMaintenanceRequestDto>
            ListMaintenanceRequests(
                string tenantKey, string unionId, string? unitId)
        {
            lock (_sync)
            {
                var result =
                    new List<PortalMaintenanceRequestDto>();
                foreach (StoredMaintenance stored
                    in _maintenance.Values)
                {
                    if (!Same(stored.TenantKey, tenantKey)
                        || !Same(stored.UnionId, unionId))
                        continue;
                    if (!string.IsNullOrWhiteSpace(unitId)
                        && !Same(stored.Dto.UnitId, unitId))
                        continue;
                    result.Add(stored.Dto);
                }
                return result;
            }
        }

        // ---------- كتابة ذرية من الأوامر ----------

        internal PortalClientRequestDto AddClientRequest(
            string tenantKey, string clientId,
            PortalClientRequestDto dto)
        {
            lock (_sync)
            {
                PortalClientRequestDto stored = dto with
                {
                    RequestId = NextId(
                        "REQ", ref _clientRequestSequence)
                };
                _clientRequests.Add(
                    new Stored<PortalClientRequestDto>(
                        tenantKey.Trim(), clientId.Trim(),
                        null, null, stored));
                return stored;
            }
        }

        internal PortalPaymentNotificationDto AddPaymentNotification(
            string tenantKey, string clientId,
            PortalPaymentNotificationDto dto)
        {
            lock (_sync)
            {
                PortalPaymentNotificationDto stored = dto with
                {
                    NotificationId = NextId(
                        "PAY", ref _paymentSequence)
                };
                _paymentNotifications.Add(
                    new Stored<PortalPaymentNotificationDto>(
                        tenantKey.Trim(), clientId.Trim(),
                        null, null, stored));
                return stored;
            }
        }

        internal PortalMaintenanceRequestDto AddMaintenanceRequest(
            string tenantKey, string unionId,
            PortalMaintenanceRequestDto dto)
        {
            lock (_sync)
            {
                PortalMaintenanceRequestDto stored = dto with
                {
                    MaintenanceRequestId = NextId(
                        "MNT", ref _maintenanceSequence),
                    ConcurrencyToken = "v1"
                };
                _maintenance[Key(tenantKey,
                    stored.MaintenanceRequestId)] =
                    new StoredMaintenance(
                        tenantKey.Trim(), unionId.Trim(), stored, 1);
                return stored;
            }
        }

        /// <summary>
        /// تصويت ذري: وجود القرار والوحدة ورمز النسخة وفتح
        /// باب التصويت وعدم سبق صوت الوحدة، كلها تحت قفل
        /// واحد فلا يمر صوتان متزامنان لوحدة واحدة.
        /// </summary>
        internal VoteOutcome TryCastVote(
            string tenantKey, string unionId, string unitId,
            string resolutionId, string concurrencyToken,
            DateTime nowUtc, out PortalResolutionDto? resolution)
        {
            lock (_sync)
            {
                resolution = null;
                if (!_resolutions.TryGetValue(
                        Key(tenantKey, unionId, resolutionId),
                        out var stored))
                    return VoteOutcome.ResolutionNotFound;
                if (!_unionHomes.ContainsKey(
                        Key(tenantKey, unionId, unitId)))
                    return VoteOutcome.UnitNotFound;
                if (!Same(stored.Dto.ConcurrencyToken,
                        concurrencyToken))
                    return VoteOutcome.TokenConflict;
                if (stored.Dto.VotingClosesAtUtc <= nowUtc)
                    return VoteOutcome.VotingClosed;
                if (!_votes.Add(Key(
                        tenantKey, unionId, resolutionId, unitId)))
                    return VoteOutcome.AlreadyVoted;
                resolution = stored.Dto with { UnitHasVoted = true };
                return VoteOutcome.Cast;
            }
        }

        /// <summary>
        /// تحديث حالة صيانة ذري برمز نسخة: اتحاد مخالف في
        /// الأمر يعني «غير موجود»، ورمز قديم يعني تعارضًا،
        /// والنجاح يزيد النسخة واحدًا.
        /// </summary>
        internal MaintenanceUpdateOutcome TryUpdateMaintenance(
            string tenantKey, string unionId,
            string maintenanceRequestId, PortalMaintenanceStatus status,
            string? note, string concurrencyToken, DateTime nowUtc,
            out PortalMaintenanceRequestDto? updated)
        {
            lock (_sync)
            {
                updated = null;
                if (!_maintenance.TryGetValue(
                        Key(tenantKey, maintenanceRequestId),
                        out StoredMaintenance? stored)
                    || !Same(stored.UnionId, unionId))
                    return MaintenanceUpdateOutcome.NotFound;
                if (!Same(stored.Dto.ConcurrencyToken,
                        concurrencyToken))
                    return MaintenanceUpdateOutcome.TokenConflict;
                int version = stored.Version + 1;
                updated = stored.Dto with
                {
                    Status = status,
                    LatestNote = string.IsNullOrWhiteSpace(note)
                        ? stored.Dto.LatestNote
                        : note.Trim(),
                    UpdatedAtUtc = nowUtc,
                    ConcurrencyToken = "v" + version.ToString(
                        CultureInfo.InvariantCulture)
                };
                _maintenance[Key(tenantKey, maintenanceRequestId)] =
                    stored with { Dto = updated, Version = version };
                return MaintenanceUpdateOutcome.Updated;
            }
        }

        // ---------- مساعدات ----------

        private List<T> Filter<T>(
            List<Stored<T>> source, string tenantKey,
            string? clientId, string? unionId, string? unitId)
        {
            lock (_sync)
            {
                var result = new List<T>();
                foreach (Stored<T> stored in source)
                {
                    if (!Same(stored.TenantKey, tenantKey))
                        continue;
                    if (clientId != null
                        && !Same(stored.ClientId, clientId))
                        continue;
                    if (unionId != null
                        && !Same(stored.UnionId, unionId))
                        continue;
                    if (unitId != null
                        && !Same(stored.UnitId, unitId))
                        continue;
                    result.Add(stored.Dto);
                }
                return result;
            }
        }

        private List<PortalDocumentDto> FilterDocuments(
            string tenantKey, string clientId)
        {
            lock (_sync)
            {
                var result = new List<PortalDocumentDto>();
                foreach (Stored<PortalDocumentDto> stored
                    in _documents.Values)
                {
                    if (Same(stored.TenantKey, tenantKey)
                        && Same(stored.ClientId, clientId))
                        result.Add(stored.Dto);
                }
                return result;
            }
        }

        private static string NextId(string prefix, ref int sequence)
        {
            sequence++;
            return prefix + "-"
                + sequence.ToString("D6", CultureInfo.InvariantCulture);
        }

        private static int ParseVersion(string? token)
        {
            if (!string.IsNullOrWhiteSpace(token))
            {
                string trimmed = token.Trim();
                if (trimmed.Length > 1
                    && (trimmed[0] == 'v' || trimmed[0] == 'V')
                    && int.TryParse(trimmed.Substring(1),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture, out int parsed)
                    && parsed > 0)
                    return parsed;
            }
            return 1;
        }

        private static bool Same(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.Ordinal);

        private static string Key(params string?[] parts)
        {
            var escaped = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                escaped[i] = Uri.EscapeDataString(
                    (parts[i] ?? string.Empty).Trim());
            return string.Join("|", escaped);
        }

        private static void RequireSeed(string? value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "قيمة بذرة مطلوبة غير موجودة.", name);
        }
    }

    /// <summary>
    /// مضيف بوابة داخلي بلا شبكة: كل عملية تمر ببوابات واحدة
    /// بالترتيب — إصدار عقد، جلسة، حد معدل، تحقق أمر، صلاحية
    /// على نطاق السجل نفسه، ثم عدم تكرار — وترد مغلف
    /// PortalResult واحدًا. الساعة قابلة للحقن للاختبار،
    /// والمخزن قابل للمشاركة بين مضيفين في العملية نفسها.
    /// </summary>
    public sealed class PortalHostSkeleton
    {
        private sealed class IdempotencyEntry
        {
            public PortalIdempotencyRecord Record { get; set; } = new();
            public object? Value { get; set; }
        }

        private sealed class RateWindow
        {
            public DateTime StartUtc { get; set; }
            public int Count { get; set; }
        }

        private readonly Func<DateTime> _utcNow;
        private readonly bool _rateLimitEnabled;
        private readonly object _gate = new();
        private readonly Dictionary<string, IdempotencyEntry>
            _idempotency = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RateWindow> _rateWindows =
            new(StringComparer.Ordinal);

        public PortalHostSkeleton(
            PortalInMemoryStore? store = null,
            Func<DateTime>? utcNow = null,
            bool enableRateLimit = true)
        {
            Store = store ?? new PortalInMemoryStore();
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _rateLimitEnabled = enableRateLimit;
        }

        public PortalInMemoryStore Store { get; }

        /// <summary>عدد سجلات عدم التكرار الحية غير المنتهية.</summary>
        public int IdempotencyRecordCount
        {
            get
            {
                lock (_gate)
                {
                    PurgeExpiredIdempotency(NowUtc());
                    return _idempotency.Count;
                }
            }
        }

        /// <summary>
        /// سجل عدم تكرار محفوظ للتشخيص: بصمة وحالة ومرجع
        /// نتيجة فقط، بلا حمولة خام. المنتهي يُحذف ويُرد null.
        /// </summary>
        public PortalIdempotencyRecord? GetIdempotencyRecord(
            PortalIdempotencyScope scope)
        {
            if (scope == null || !scope.IsValid) return null;
            lock (_gate)
            {
                string key = scope.StorageKey();
                if (!_idempotency.TryGetValue(
                        key, out IdempotencyEntry? entry))
                    return null;
                if (entry.Record.ExpiresAtUtc <= NowUtc())
                {
                    _idempotency.Remove(key);
                    return null;
                }
                return entry.Record;
            }
        }

        // ---------- قراءة بوابة العميل ----------

        public PortalResult<PortalClientHomeDto> GetClientHome(
            PortalPrincipal? principal, string? clientId,
            string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalClientHomeDto>(gate, corr);
            PortalClientHomeDto? home = string.IsNullOrWhiteSpace(clientId)
                ? null
                : Store.GetClientHome(principal!.TenantKey, clientId);
            if (home == null)
                return Fail<PortalClientHomeDto>(
                    PortalErrorCode.NotFound, corr);
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                principal, PortalAction.Read,
                PortalResourceKind.ClientFile,
                ClientScope(principal!, home.ClientId), now);
            return decision.Allowed
                ? PortalResult<PortalClientHomeDto>.Ok(home, corr)
                : Fail<PortalClientHomeDto>(decision.ErrorCode, corr);
        }

        public PortalResult<PortalPageResult<PortalStatementLineDto>>
            GetClientStatement(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalStatementLineDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.ClientStatement,
                ClientScope(principal!, clientId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalStatementLineDto>>(
                    decision.ErrorCode, corr);
            List<PortalStatementLineDto> items =
                Store.ListStatementLines(
                    principal!.TenantKey, clientId!);
            items.Sort((a, b) =>
            {
                int byDate = a.Date.CompareTo(b.Date);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.LineId, b.LineId);
            });
            return PortalResult<
                PortalPageResult<PortalStatementLineDto>>.Ok(
                    Page(items, page), corr);
        }

        public PortalResult<PortalPageResult<PortalDueItemDto>>
            GetClientDues(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalDueItemDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.ClientStatement,
                ClientScope(principal!, clientId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalDueItemDto>>(
                    decision.ErrorCode, corr);
            List<PortalDueItemDto> items =
                Store.ListDueItems(principal!.TenantKey, clientId!);
            items.Sort((a, b) =>
            {
                int byDate = a.DueDate.CompareTo(b.DueDate);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.DueItemId, b.DueItemId);
            });
            return PortalResult<PortalPageResult<PortalDueItemDto>>.Ok(
                Page(items, page), corr);
        }

        public PortalResult<PortalPageResult<PortalDocumentDto>>
            GetClientDocuments(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalDocumentDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.ClientDocument,
                ClientScope(principal!, clientId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalDocumentDto>>(
                    decision.ErrorCode, corr);
            List<PortalDocumentDto> items =
                Store.ListDocuments(principal!.TenantKey, clientId!);
            items.Sort((a, b) =>
            {
                int byDate = b.UploadedAtUtc.CompareTo(a.UploadedAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.DocumentId, b.DocumentId);
            });
            return PortalResult<PortalPageResult<PortalDocumentDto>>.Ok(
                Page(items, page), corr);
        }

        /// <summary>
        /// طلب تنزيل مستند: صلاحية التنزيل على نطاق صاحب
        /// المستند نفسه، والمنتهي كغير الموجود. الهيكل يرد
        /// بيانات المستند فقط؛ رابط التنزيل قصير العمر
        /// والبايتات مسؤولية مضيف الشبكة لاحقًا.
        /// </summary>
        public PortalResult<PortalDocumentDto> RequestDocumentDownload(
            PortalPrincipal? principal, string? documentId,
            string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalDocumentDto>(gate, corr);
            if (string.IsNullOrWhiteSpace(documentId)
                || !Store.TryGetDocument(
                    principal!.TenantKey, documentId,
                    out PortalDocumentDto? document,
                    out string? ownerClientId)
                || document == null
                || (document.ExpiresAtUtc != null
                    && document.ExpiresAtUtc.Value <= now))
                return Fail<PortalDocumentDto>(
                    PortalErrorCode.NotFound, corr);
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                principal, PortalAction.Download,
                PortalResourceKind.ClientDocument,
                ClientScope(principal!, ownerClientId), now);
            return decision.Allowed
                ? PortalResult<PortalDocumentDto>.Ok(document, corr)
                : Fail<PortalDocumentDto>(decision.ErrorCode, corr);
        }

        public PortalResult<PortalPageResult<PortalClientRequestDto>>
            GetClientRequests(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalClientRequestDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.ClientRequest,
                ClientScope(principal!, clientId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalClientRequestDto>>(
                    decision.ErrorCode, corr);
            List<PortalClientRequestDto> items =
                Store.ListClientRequests(
                    principal!.TenantKey, clientId!);
            items.Sort((a, b) =>
            {
                int byDate = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(b.RequestId, a.RequestId);
            });
            return PortalResult<
                PortalPageResult<PortalClientRequestDto>>.Ok(
                    Page(items, page), corr);
        }

        public PortalResult<
            PortalPageResult<PortalPaymentNotificationDto>>
            GetPaymentNotifications(
                PortalPrincipal? principal, string? clientId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<
                    PortalPageResult<PortalPaymentNotificationDto>>(
                        gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.PaymentNotification,
                ClientScope(principal!, clientId), now);
            if (!decision.Allowed)
                return Fail<
                    PortalPageResult<PortalPaymentNotificationDto>>(
                        decision.ErrorCode, corr);
            List<PortalPaymentNotificationDto> items =
                Store.ListPaymentNotifications(
                    principal!.TenantKey, clientId!);
            items.Sort((a, b) =>
            {
                int byDate = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(
                        b.NotificationId, a.NotificationId);
            });
            return PortalResult<
                PortalPageResult<PortalPaymentNotificationDto>>.Ok(
                    Page(items, page), corr);
        }

        // ---------- قراءة بوابة اتحاد الملاك ----------

        public PortalResult<PortalUnionHomeDto> GetUnionHome(
            PortalPrincipal? principal, string? unionId,
            string? unitId, string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalUnionHomeDto>(gate, corr);
            PortalUnionHomeDto? home =
                string.IsNullOrWhiteSpace(unionId)
                || string.IsNullOrWhiteSpace(unitId)
                    ? null
                    : Store.GetUnionHome(
                        principal!.TenantKey, unionId, unitId);
            if (home == null)
                return Fail<PortalUnionHomeDto>(
                    PortalErrorCode.NotFound, corr);
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                principal, PortalAction.Read,
                PortalResourceKind.UnionUnit,
                UnionScope(principal!, home.UnionId, home.UnitId), now);
            return decision.Allowed
                ? PortalResult<PortalUnionHomeDto>.Ok(home, corr)
                : Fail<PortalUnionHomeDto>(decision.ErrorCode, corr);
        }

        public PortalResult<PortalPageResult<PortalUnitClaimDto>>
            GetUnitClaims(
                PortalPrincipal? principal, string? unionId,
                string? unitId, PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalUnitClaimDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.UnionUnit,
                UnionScope(principal!, unionId, unitId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalUnitClaimDto>>(
                    decision.ErrorCode, corr);
            List<PortalUnitClaimDto> items = Store.ListUnitClaims(
                principal!.TenantKey, unionId!, unitId!);
            items.Sort((a, b) =>
            {
                int byDate = a.DueDate.CompareTo(b.DueDate);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.ClaimId, b.ClaimId);
            });
            return PortalResult<PortalPageResult<PortalUnitClaimDto>>.Ok(
                Page(items, page), corr);
        }

        public PortalResult<PortalPageResult<PortalUnionReceiptDto>>
            GetUnitReceipts(
                PortalPrincipal? principal, string? unionId,
                string? unitId, PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalUnionReceiptDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.UnionUnit,
                UnionScope(principal!, unionId, unitId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalUnionReceiptDto>>(
                    decision.ErrorCode, corr);
            List<PortalUnionReceiptDto> items = Store.ListUnitReceipts(
                principal!.TenantKey, unionId!, unitId!);
            items.Sort((a, b) =>
            {
                int byDate = b.IssuedOn.CompareTo(a.IssuedOn);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.ReceiptId, b.ReceiptId);
            });
            return PortalResult<
                PortalPageResult<PortalUnionReceiptDto>>.Ok(
                    Page(items, page), corr);
        }

        public PortalResult<PortalPageResult<PortalAnnouncementDto>>
            GetAnnouncements(
                PortalPrincipal? principal, string? unionId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalAnnouncementDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.UnionAnnouncement,
                UnionScope(principal!, unionId, null), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalAnnouncementDto>>(
                    decision.ErrorCode, corr);
            List<PortalAnnouncementDto> items =
                Store.ListAnnouncements(principal!.TenantKey, unionId!);
            items.Sort((a, b) =>
            {
                int byDate =
                    b.PublishedAtUtc.CompareTo(a.PublishedAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(
                        a.AnnouncementId, b.AnnouncementId);
            });
            return PortalResult<
                PortalPageResult<PortalAnnouncementDto>>.Ok(
                    Page(items, page), corr);
        }

        public PortalResult<PortalPageResult<PortalMeetingDto>>
            GetMeetings(
                PortalPrincipal? principal, string? unionId,
                PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalMeetingDto>>(
                    gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.UnionMeeting,
                UnionScope(principal!, unionId, null), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalMeetingDto>>(
                    decision.ErrorCode, corr);
            List<PortalMeetingDto> items =
                Store.ListMeetings(principal!.TenantKey, unionId!);
            items.Sort((a, b) =>
            {
                int byDate = a.StartsAtUtc.CompareTo(b.StartsAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(a.MeetingId, b.MeetingId);
            });
            return PortalResult<PortalPageResult<PortalMeetingDto>>.Ok(
                Page(items, page), corr);
        }

        /// <summary>
        /// قرارات اتحاد كما تراها وحدة بعينها: علم تصويت
        /// الوحدة لا يظهر إلا لصاحبها أو مجلس اتحادها أو
        /// المكتب، فلا يتسرب تصويت وحدة لجارها.
        /// </summary>
        public PortalResult<PortalPageResult<PortalResolutionDto>>
            GetResolutions(
                PortalPrincipal? principal, string? unionId,
                string? unitId, PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalPageResult<PortalResolutionDto>>(
                    gate, corr);
            if (string.IsNullOrWhiteSpace(unionId)
                || string.IsNullOrWhiteSpace(unitId))
                return Fail<PortalPageResult<PortalResolutionDto>>(
                    PortalErrorCode.NotFound, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.UnionResolution,
                UnionScope(principal!, unionId, unitId), now);
            if (!decision.Allowed)
                return Fail<PortalPageResult<PortalResolutionDto>>(
                    decision.ErrorCode, corr);
            if (!CanSeeUnitVoteState(
                    principal!, unionId!, unitId!, now))
                return Fail<PortalPageResult<PortalResolutionDto>>(
                    PortalErrorCode.NotFound, corr);
            List<PortalResolutionDto> stored =
                Store.ListResolutions(principal!.TenantKey, unionId!);
            var items = new List<PortalResolutionDto>(stored.Count);
            foreach (PortalResolutionDto resolution in stored)
            {
                items.Add(resolution with
                {
                    UnitHasVoted = Store.HasVoted(
                        principal!.TenantKey, unionId!,
                        resolution.ResolutionId, unitId!)
                });
            }
            items.Sort((a, b) =>
            {
                int byDate =
                    a.VotingClosesAtUtc.CompareTo(b.VotingClosesAtUtc);
                return byDate != 0 ? byDate
                    : string.CompareOrdinal(
                        a.ResolutionId, b.ResolutionId);
            });
            return PortalResult<PortalPageResult<PortalResolutionDto>>.Ok(
                Page(items, page), corr);
        }

        /// <summary>
        /// طلبات صيانة اتحاد: وحدة بعينها لصاحبها، وبلا وحدة
        /// (null) لمجلس الاتحاد والمكتب فقط — العضو العادي
        /// يُردّ «غير موجود» فلا يعدّ طلبات جيرانه.
        /// </summary>
        public PortalResult<
            PortalPageResult<PortalMaintenanceRequestDto>>
            GetMaintenanceRequests(
                PortalPrincipal? principal, string? unionId,
                string? unitId = null, PortalPageRequest? page = null,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<
                    PortalPageResult<PortalMaintenanceRequestDto>>(
                        gate, corr);
            PortalAccessDecision decision = EvaluateTarget(
                principal!, PortalAction.Read,
                PortalResourceKind.MaintenanceRequest,
                UnionScope(principal!, unionId, unitId), now);
            if (!decision.Allowed)
                return Fail<
                    PortalPageResult<PortalMaintenanceRequestDto>>(
                        decision.ErrorCode, corr);
            List<PortalMaintenanceRequestDto> items =
                Store.ListMaintenanceRequests(
                    principal!.TenantKey, unionId!, unitId);
            items.Sort(MaintenanceNewestFirst);
            return PortalResult<
                PortalPageResult<PortalMaintenanceRequestDto>>.Ok(
                    Page(items, page), corr);
        }

        public PortalResult<PortalMaintenanceRequestDto>
            GetMaintenanceRequest(
                PortalPrincipal? principal,
                string? maintenanceRequestId,
                string? correlationId = null)
        {
            PortalErrorCode gate = BeginRead(
                principal, correlationId, out DateTime now,
                out string corr);
            if (gate != PortalErrorCode.None)
                return Fail<PortalMaintenanceRequestDto>(gate, corr);
            if (string.IsNullOrWhiteSpace(maintenanceRequestId)
                || !Store.TryGetMaintenance(
                    principal!.TenantKey, maintenanceRequestId,
                    out PortalMaintenanceRequestDto? dto,
                    out string? unionId)
                || dto == null)
                return Fail<PortalMaintenanceRequestDto>(
                    PortalErrorCode.NotFound, corr);
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                principal, PortalAction.Read,
                PortalResourceKind.MaintenanceRequest,
                UnionScope(principal!, unionId, dto.UnitId), now);
            return decision.Allowed
                ? PortalResult<PortalMaintenanceRequestDto>.Ok(dto, corr)
                : Fail<PortalMaintenanceRequestDto>(
                    decision.ErrorCode, corr);
        }

        private static int MaintenanceNewestFirst(
            PortalMaintenanceRequestDto a,
            PortalMaintenanceRequestDto b)
        {
            int byDate = b.UpdatedAtUtc.CompareTo(a.UpdatedAtUtc);
            return byDate != 0 ? byDate
                : string.CompareOrdinal(
                    b.MaintenanceRequestId, a.MaintenanceRequestId);
        }

        // ---------- أوامر كتابة البوابة ----------

        public PortalResult<PortalClientRequestDto> SubmitClientRequest(
            PortalPrincipal? principal,
            SubmitClientRequestCommand? command)
        {
            if (command == null)
                return Fail<PortalClientRequestDto>(
                    PortalErrorCode.Validation, string.Empty);
            return DispatchWriteCore(
                principal, command, nameof(SubmitClientRequest),
                () => PortalAuthorization.Evaluate(
                    principal, PortalAction.Create,
                    PortalResourceKind.ClientRequest,
                    ClientScope(principal, command.ClientId), NowUtc()),
                Canonical(
                    command.ClientId, command.Category.ToString(),
                    command.Subject, command.Body),
                () =>
                {
                    if (!Store.ClientExists(
                            principal!.TenantKey, command.ClientId))
                        return Fail<PortalClientRequestDto>(
                            PortalErrorCode.NotFound,
                            command.CorrelationId);
                    DateTime now = NowUtc();
                    PortalClientRequestDto created =
                        Store.AddClientRequest(
                            principal.TenantKey, command.ClientId,
                            new PortalClientRequestDto
                            {
                                Category = command.Category,
                                Subject = command.Subject.Trim(),
                                Body = command.Body.Trim(),
                                Status = PortalClientRequestStatus.Open,
                                CreatedAtUtc = now,
                                UpdatedAtUtc = now
                            });
                    return PortalResult<PortalClientRequestDto>.Ok(
                        created, command.CorrelationId);
                },
                dto => dto.RequestId);
        }

        /// <summary>
        /// إشعار دفع العميل: يُحفظ «قيد التحقق» فقط، فلا قيد
        /// ولا تغيير رصيد حتى يعتمده المكتب خارج البوابة.
        /// </summary>
        public PortalResult<PortalPaymentNotificationDto>
            NotifyClientPayment(
                PortalPrincipal? principal,
                NotifyClientPaymentCommand? command)
        {
            if (command == null)
                return Fail<PortalPaymentNotificationDto>(
                    PortalErrorCode.Validation, string.Empty);
            return DispatchWriteCore(
                principal, command, nameof(NotifyClientPayment),
                () => PortalAuthorization.Evaluate(
                    principal, PortalAction.Create,
                    PortalResourceKind.PaymentNotification,
                    ClientScope(principal, command.ClientId), NowUtc()),
                Canonical(
                    command.ClientId,
                    DecimalCanonical(command.Amount),
                    (command.Currency ?? string.Empty).Trim()
                        .ToUpperInvariant(),
                    command.PaidOn.Date.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    command.Method, command.Reference),
                () =>
                {
                    if (!Store.ClientExists(
                            principal!.TenantKey, command.ClientId))
                        return Fail<PortalPaymentNotificationDto>(
                            PortalErrorCode.NotFound,
                            command.CorrelationId);
                    PortalPaymentNotificationDto created =
                        Store.AddPaymentNotification(
                            principal.TenantKey, command.ClientId,
                            new PortalPaymentNotificationDto
                            {
                                Amount = command.Amount,
                                Currency = command.Currency.Trim()
                                    .ToUpperInvariant(),
                                PaidOn = command.PaidOn.Date,
                                Method = command.Method.Trim(),
                                Reference =
                                    string.IsNullOrWhiteSpace(
                                        command.Reference)
                                        ? null
                                        : command.Reference.Trim(),
                                Status = PortalPaymentNotificationStatus
                                    .PendingVerification,
                                CreatedAtUtc = NowUtc()
                            });
                    return PortalResult<
                        PortalPaymentNotificationDto>.Ok(
                            created, command.CorrelationId);
                },
                dto => dto.NotificationId);
        }

        public PortalResult<PortalMaintenanceRequestDto>
            SubmitMaintenanceRequest(
                PortalPrincipal? principal,
                SubmitMaintenanceRequestCommand? command)
        {
            if (command == null)
                return Fail<PortalMaintenanceRequestDto>(
                    PortalErrorCode.Validation, string.Empty);
            return DispatchWriteCore(
                principal, command, nameof(SubmitMaintenanceRequest),
                () => PortalAuthorization.Evaluate(
                    principal, PortalAction.Create,
                    PortalResourceKind.MaintenanceRequest,
                    UnionScope(
                        principal, command.UnionId, command.UnitId),
                    NowUtc()),
                Canonical(
                    command.UnionId, command.UnitId, command.Title,
                    command.Description,
                    command.Priority.ToString()),
                () =>
                {
                    if (!Store.UnionUnitExists(
                            principal!.TenantKey, command.UnionId,
                            command.UnitId))
                        return Fail<PortalMaintenanceRequestDto>(
                            PortalErrorCode.NotFound,
                            command.CorrelationId);
                    DateTime now = NowUtc();
                    PortalMaintenanceRequestDto created =
                        Store.AddMaintenanceRequest(
                            principal.TenantKey, command.UnionId,
                            new PortalMaintenanceRequestDto
                            {
                                UnitId = command.UnitId.Trim(),
                                Title = command.Title.Trim(),
                                Description =
                                    command.Description.Trim(),
                                Priority = command.Priority,
                                Status = PortalMaintenanceStatus.Open,
                                CreatedAtUtc = now,
                                UpdatedAtUtc = now
                            });
                    return PortalResult<
                        PortalMaintenanceRequestDto>.Ok(
                            created, command.CorrelationId);
                },
                dto => dto.MaintenanceRequestId);
        }

        /// <summary>
        /// صوت وحدة في قرار: صلاحية التصويت لوحدتها، ورمز
        /// نسخة القرار، وباب تصويت مفتوح، وصوت واحد للوحدة
        /// مهما تعددت مفاتيح عدم التكرار.
        /// </summary>
        public PortalResult<PortalResolutionDto> CastUnionVote(
            PortalPrincipal? principal, CastUnionVoteCommand? command)
        {
            if (command == null)
                return Fail<PortalResolutionDto>(
                    PortalErrorCode.Validation, string.Empty);
            return DispatchWriteCore(
                principal, command, nameof(CastUnionVote),
                () => PortalAuthorization.Evaluate(
                    principal, PortalAction.Vote,
                    PortalResourceKind.UnionResolution,
                    UnionScope(
                        principal, command.UnionId, command.UnitId),
                    NowUtc()),
                Canonical(
                    command.UnionId, command.UnitId,
                    command.ResolutionId, command.Choice.ToString(),
                    command.ConcurrencyToken),
                () =>
                {
                    PortalInMemoryStore.VoteOutcome outcome =
                        Store.TryCastVote(
                            principal!.TenantKey, command.UnionId,
                            command.UnitId, command.ResolutionId,
                            command.ConcurrencyToken, NowUtc(),
                            out PortalResolutionDto? resolution);
                    switch (outcome)
                    {
                        case PortalInMemoryStore.VoteOutcome.Cast:
                            return PortalResult<PortalResolutionDto>.Ok(
                                resolution!, command.CorrelationId);
                        case PortalInMemoryStore.VoteOutcome
                            .ResolutionNotFound:
                        case PortalInMemoryStore.VoteOutcome
                            .UnitNotFound:
                            return Fail<PortalResolutionDto>(
                                PortalErrorCode.NotFound,
                                command.CorrelationId);
                        default:
                            return Fail<PortalResolutionDto>(
                                PortalErrorCode.Conflict,
                                command.CorrelationId);
                    }
                },
                dto => dto.ResolutionId);
        }

        /// <summary>
        /// تحديث حالة صيانة: مصفوفة العقود لا تعرّف فعل
        /// Update لطلب الصيانة، فالمضيف يفرض قاعدة أضيق
        /// صريحة — قراءة مسموحة على نطاق الطلب نفسه زائد
        /// إدارة فعلية: مدير/مشرف مكتب أو مجلس الاتحاد نفسه.
        /// العضو العادي والمشاهد لا يحدّثان حالة أبدًا.
        /// </summary>
        public PortalResult<PortalMaintenanceRequestDto>
            UpdateMaintenanceRequest(
                PortalPrincipal? principal,
                UpdateMaintenanceRequestCommand? command)
        {
            if (command == null)
                return Fail<PortalMaintenanceRequestDto>(
                    PortalErrorCode.Validation, string.Empty);
            PortalMaintenanceRequestDto? existing = null;
            string? existingUnionId = null;
            if (principal != null
                && !string.IsNullOrWhiteSpace(
                    command.MaintenanceRequestId))
            {
                Store.TryGetMaintenance(
                    principal.TenantKey, command.MaintenanceRequestId,
                    out existing, out existingUnionId);
            }
            return DispatchWriteCore(
                principal, command, nameof(UpdateMaintenanceRequest),
                () => AuthorizeMaintenanceUpdate(
                    principal!, existing, existingUnionId, NowUtc()),
                Canonical(
                    command.UnionId, command.MaintenanceRequestId,
                    command.Status.ToString(), command.Note,
                    command.ConcurrencyToken),
                () =>
                {
                    PortalInMemoryStore.MaintenanceUpdateOutcome
                        outcome = Store.TryUpdateMaintenance(
                            principal!.TenantKey, command.UnionId,
                            command.MaintenanceRequestId,
                            command.Status, command.Note,
                            command.ConcurrencyToken, NowUtc(),
                            out PortalMaintenanceRequestDto? updated);
                    switch (outcome)
                    {
                        case PortalInMemoryStore
                            .MaintenanceUpdateOutcome.Updated:
                            return PortalResult<
                                PortalMaintenanceRequestDto>.Ok(
                                    updated!, command.CorrelationId);
                        case PortalInMemoryStore
                            .MaintenanceUpdateOutcome.NotFound:
                            return Fail<PortalMaintenanceRequestDto>(
                                PortalErrorCode.NotFound,
                                command.CorrelationId);
                        default:
                            return Fail<PortalMaintenanceRequestDto>(
                                PortalErrorCode.Conflict,
                                command.CorrelationId);
                    }
                },
                dto => dto.MaintenanceRequestId);
        }

        private PortalAccessDecision AuthorizeMaintenanceUpdate(
            PortalPrincipal principal,
            PortalMaintenanceRequestDto? existing,
            string? existingUnionId, DateTime now)
        {
            if (existing == null)
                return PortalAccessDecision.Deny(
                    PortalErrorCode.NotFound);
            PortalAccessDecision read = PortalAuthorization.Evaluate(
                principal, PortalAction.Read,
                PortalResourceKind.MaintenanceRequest,
                UnionScope(principal, existingUnionId, existing.UnitId),
                now);
            if (!read.Allowed) return read;
            if (principal.Kind == PortalPrincipalKind.OfficeUser)
            {
                return principal.OfficeRole == PortalOfficeRole.Manager
                        || principal.OfficeRole == PortalOfficeRole.Admin
                    ? PortalAccessDecision.Allow()
                    : PortalAccessDecision.Deny(
                        PortalErrorCode.Forbidden);
            }
            return HasActiveGrant(
                    principal, existingUnionId, null,
                    PortalPermission.ManageUnion, now)
                ? PortalAccessDecision.Allow()
                : PortalAccessDecision.Deny(
                    PortalErrorCode.Forbidden);
        }

        // ---------- خط الكتابة: صلاحية ثم عدم تكرار ----------

        /// <summary>
        /// خط كتابة عام لنقاط نهاية مستقبلية داخل المضيف:
        /// المعالج كود خادم موثوق، لكنه لا يُستدعى إلا بعد
        /// إصدار وجلسة وحد معدل وتحقق وصلاحية، ونتيجته
        /// الناجحة تُحفظ لمفتاح عدم التكرار فتُعاد كما هي.
        /// الحمولة القياسية يبنيها المستدعي بترتيب حقول ثابت
        /// وبلا مفتاح تتبع أو وقت طلب، فإعادة الإرسال بعد
        /// انقطاع تطابق الأصل ولو تغيّر مفتاح تتبعها.
        /// </summary>
        public PortalResult<T> DispatchWrite<T>(
            PortalPrincipal? principal, PortalCommand? command,
            string operation, PortalAction action,
            PortalResourceKind kind, PortalResourceScope? scope,
            string canonicalPayload, Func<PortalResult<T>> handler)
            where T : class
        {
            if (command == null)
                return Fail<T>(
                    PortalErrorCode.Validation, string.Empty);
            if (handler == null)
                return Fail<T>(
                    PortalErrorCode.Internal, command.CorrelationId);
            return DispatchWriteCore(
                principal, command, operation,
                () => PortalAuthorization.Evaluate(
                    principal, action, kind, scope, NowUtc()),
                canonicalPayload, handler, null);
        }

        private PortalResult<T> DispatchWriteCore<T>(
            PortalPrincipal? principal, PortalCommand command,
            string operation,
            Func<PortalAccessDecision> authorize,
            string canonicalPayload, Func<PortalResult<T>> handler,
            Func<T, string>? resultReference)
            where T : class
        {
            string corr = NormalizeCorrelation(command.CorrelationId);
            if (!PortalApiVersion.IsSupported(command.ApiVersion))
                return Fail<T>(
                    PortalErrorCode.UnsupportedVersion, corr);
            DateTime now = NowUtc();
            if (!IsSessionAccepted(principal, now))
                return Fail<T>(PortalErrorCode.Unauthorized, corr);
            if (!TryConsumeRate(principal!, isWrite: true, now))
                return Fail<T>(PortalErrorCode.RateLimited, corr);
            PortalValidationResult validation = command.Validate();
            if (!validation.IsValid)
            {
                return new PortalResult<T>
                {
                    Success = false,
                    ErrorCode = PortalErrorCode.Validation,
                    ErrorMessageArabic =
                        string.Join(" ", validation.Errors),
                    CorrelationId = corr
                };
            }
            if (string.IsNullOrWhiteSpace(operation))
                return Fail<T>(PortalErrorCode.Internal, corr);

            // الصلاحية قبل عدم التكرار دائمًا: نتيجة محفوظة
            // لا تصل لمن سُحبت صلاحيته بعد التنفيذ الأول.
            PortalAccessDecision decision = authorize();
            if (!decision.Allowed)
                return Fail<T>(decision.ErrorCode, corr);

            var scope = new PortalIdempotencyScope
            {
                TenantKey = principal!.TenantKey.Trim(),
                PrincipalId = principal.PrincipalId.Trim(),
                Operation = operation.Trim(),
                Key = command.IdempotencyKey.Trim()
            };
            string fingerprint = PortalIdempotency.ComputeFingerprint(
                canonicalPayload ?? string.Empty);
            string storageKey = scope.StorageKey();
            IdempotencyEntry entry;
            lock (_gate)
            {
                _idempotency.TryGetValue(
                    storageKey, out IdempotencyEntry? existing);
                if (existing != null
                    && existing.Record.ExpiresAtUtc <= now)
                {
                    _idempotency.Remove(storageKey);
                    existing = null;
                }
                PortalIdempotencyDecision idempotencyDecision =
                    PortalIdempotency.Decide(
                        existing?.Record, scope, fingerprint, now);
                switch (idempotencyDecision)
                {
                    case PortalIdempotencyDecision.Replay:
                        return existing!.Value is T replayValue
                            ? PortalResult<T>.Ok(
                                replayValue, corr, isReplay: true)
                            : Fail<T>(
                                PortalErrorCode.DuplicateRequest,
                                corr);
                    case PortalIdempotencyDecision
                        .ConflictDifferentPayload:
                        return Fail<T>(
                            PortalErrorCode.DuplicateRequest, corr);
                    case PortalIdempotencyDecision.WaitInProgress:
                        return Fail<T>(
                            PortalErrorCode.InProgress, corr);
                }
                // Execute أو RetryAfterFailure: احجز المفتاح
                // «قيد التنفيذ» قبل إطلاق القفل، فطلب متزامن
                // بالمفتاح نفسه ينتظر ولا ينفّذ ثانيًا.
                entry = new IdempotencyEntry
                {
                    Record = new PortalIdempotencyRecord
                    {
                        Scope = scope,
                        Fingerprint = fingerprint,
                        State = PortalIdempotencyState.InProgress,
                        CreatedAtUtc = now,
                        ExpiresAtUtc =
                            PortalIdempotency.ExpiryFrom(now)
                    }
                };
                _idempotency[storageKey] = entry;
            }

            PortalResult<T> result;
            try
            {
                result = handler();
            }
            catch (Exception)
            {
                // نص الاستثناء الداخلي لا يعبر الحدود أبدًا.
                CompleteIdempotency(
                    storageKey, entry,
                    PortalIdempotencyState.Failed, null, null);
                return Fail<T>(PortalErrorCode.Internal, corr);
            }
            if (result == null
                || (result.Success && result.Value == null))
            {
                CompleteIdempotency(
                    storageKey, entry,
                    PortalIdempotencyState.Failed, null, null);
                return Fail<T>(PortalErrorCode.Internal, corr);
            }
            if (!result.Success)
            {
                // رفض عمل حتمي (تعارض/غير موجود): فشل يجوز
                // بعده إعادة الإرسال بالمفتاح نفسه مصححًا.
                CompleteIdempotency(
                    storageKey, entry,
                    PortalIdempotencyState.Failed, null, null);
                return result with
                {
                    CorrelationId = corr,
                    IsIdempotentReplay = false
                };
            }
            string? reference = null;
            try
            {
                reference = resultReference?.Invoke(result.Value!);
            }
            catch (Exception)
            {
                reference = null;
            }
            CompleteIdempotency(
                storageKey, entry,
                PortalIdempotencyState.Completed,
                result.Value, reference);
            return result with
            {
                CorrelationId = corr,
                IsIdempotentReplay = false
            };
        }

        private void CompleteIdempotency(
            string storageKey, IdempotencyEntry entry,
            PortalIdempotencyState state, object? value,
            string? resultReference)
        {
            lock (_gate)
            {
                // لا نكتب فوق حجز أحدث حلّ محل حجزنا بعد
                // انتهاء حفظه أثناء تنفيذ طويل.
                if (!_idempotency.TryGetValue(
                        storageKey, out IdempotencyEntry? current)
                    || !ReferenceEquals(current, entry))
                    return;
                entry.Value = value;
                entry.Record = entry.Record with
                {
                    State = state,
                    ResultReference = resultReference,
                    CompletedAtUtc =
                        state == PortalIdempotencyState.Completed
                            ? NowUtc()
                            : null
                };
            }
        }

        private void PurgeExpiredIdempotency(DateTime now)
        {
            var expired = new List<string>();
            foreach (KeyValuePair<string, IdempotencyEntry> pair
                in _idempotency)
            {
                if (pair.Value.Record.ExpiresAtUtc <= now)
                    expired.Add(pair.Key);
            }
            foreach (string key in expired)
                _idempotency.Remove(key);
        }

        // ---------- بوابات مشتركة ----------

        private PortalErrorCode BeginRead(
            PortalPrincipal? principal, string? correlationId,
            out DateTime now, out string corr)
        {
            now = NowUtc();
            corr = NormalizeCorrelation(correlationId);
            if (!IsSessionAccepted(principal, now))
                return PortalErrorCode.Unauthorized;
            if (!TryConsumeRate(principal!, isWrite: false, now))
                return PortalErrorCode.RateLimited;
            return PortalErrorCode.None;
        }

        /// <summary>
        /// قبول جلسة: صالحة زمنيًا، عمرها لا يتجاوز سقف
        /// العقود، ورقم إلغائها يطابق المضبوط في المخزن إن
        /// ضُبط. الهوية نفسها تحقق منها مضيف الشبكة قبلنا.
        /// </summary>
        private bool IsSessionAccepted(
            PortalPrincipal? principal, DateTime now)
        {
            if (principal == null
                || !principal.IsSessionValidAt(now))
                return false;
            if (principal.SessionExpiresAtUtc
                    - principal.AuthenticatedAtUtc
                > PortalSessionClaims.MaxLifetime)
                return false;
            if (Store.TryGetRevocationVersion(
                    principal.TenantKey, principal.PrincipalId,
                    out int currentVersion)
                && principal.RevocationVersion != currentVersion)
                return false;
            return true;
        }

        /// <summary>
        /// حد معدل نافذة ثابتة لكل شركة×فاعل×قراءة/كتابة
        /// بأرقام العقود الافتراضية. يُستهلك بعد الجلسة وقبل
        /// التحقق والصلاحية، فيُحسب الطلب المرفوض أيضًا.
        /// </summary>
        private bool TryConsumeRate(
            PortalPrincipal principal, bool isWrite, DateTime now)
        {
            if (!_rateLimitEnabled) return true;
            PortalRateLimitPolicy policy =
                PortalRateLimitPolicy.DefaultFor(
                    principal.Kind, isWrite);
            string key = string.Join("|",
                Uri.EscapeDataString(principal.TenantKey.Trim()),
                Uri.EscapeDataString(principal.PrincipalId.Trim()),
                isWrite ? "write" : "read");
            lock (_gate)
            {
                if (!_rateWindows.TryGetValue(
                        key, out RateWindow? window)
                    || now >= window.StartUtc.AddSeconds(
                        policy.WindowSeconds))
                {
                    window = new RateWindow
                    {
                        StartUtc = now,
                        Count = 0
                    };
                    _rateWindows[key] = window;
                }
                window.Count++;
                return window.Count <= policy.PermitLimit;
            }
        }

        private PortalAccessDecision EvaluateTarget(
            PortalPrincipal principal, PortalAction action,
            PortalResourceKind kind, PortalResourceScope scope,
            DateTime now)
        {
            // هدف بلا معرّف لا نطاق له: غير موجود، لا ممنوع.
            bool targetMissing =
                (kind == PortalResourceKind.ClientFile
                    || kind == PortalResourceKind.ClientStatement
                    || kind == PortalResourceKind.ClientDocument
                    || kind == PortalResourceKind.ClientRequest
                    || kind == PortalResourceKind.PaymentNotification)
                    ? string.IsNullOrWhiteSpace(scope.ClientId)
                    : string.IsNullOrWhiteSpace(scope.UnionId);
            if (targetMissing)
                return PortalAccessDecision.Deny(
                    PortalErrorCode.NotFound);
            return PortalAuthorization.Evaluate(
                principal, action, kind, scope, now);
        }

        private bool CanSeeUnitVoteState(
            PortalPrincipal principal, string unionId, string unitId,
            DateTime now)
        {
            if (principal.Kind == PortalPrincipalKind.OfficeUser)
                return true;
            if (principal.Kind != PortalPrincipalKind.UnionMember)
                return false;
            return HasActiveGrant(
                    principal, unionId, unitId,
                    PortalPermission.ReadUnionMeetings, now)
                || HasActiveGrant(
                    principal, unionId, null,
                    PortalPermission.ManageUnion, now);
        }

        private static bool HasActiveGrant(
            PortalPrincipal principal, string? unionId,
            string? unitId, PortalPermission permission, DateTime now)
        {
            if (principal.Grants == null) return false;
            foreach (PortalGrant grant in principal.Grants)
            {
                if (grant.PrincipalKind != principal.Kind
                    || !SameId(grant.TenantKey, principal.TenantKey)
                    || !SameId(
                        grant.PrincipalId, principal.PrincipalId)
                    || !SameId(grant.UnionId, unionId)
                    || (unitId != null
                        && !SameId(grant.UnitId, unitId))
                    || (grant.Permissions & permission) == 0
                    || !grant.IsActiveAt(now))
                    continue;
                return true;
            }
            return false;
        }

        private static bool SameId(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.Ordinal);

        private static PortalResourceScope ClientScope(
            PortalPrincipal? principal, string? clientId) => new()
            {
                TenantKey = principal?.TenantKey ?? string.Empty,
                ClientId = clientId
            };

        private static PortalResourceScope UnionScope(
            PortalPrincipal? principal, string? unionId,
            string? unitId) => new()
            {
                TenantKey = principal?.TenantKey ?? string.Empty,
                UnionId = unionId,
                UnitId = unitId
            };

        private static PortalPageResult<T> Page<T>(
            List<T> sortedItems, PortalPageRequest? page)
        {
            PortalPageRequest normalized =
                (page ?? new PortalPageRequest(1, 20)).Normalized();
            var items = new List<T>();
            if (normalized.Skip < 0
                || normalized.Skip >= sortedItems.Count)
            {
                return new PortalPageResult<T>(
                    items, sortedItems.Count,
                    normalized.Page, normalized.PageSize);
            }
            for (int i = normalized.Skip;
                i < sortedItems.Count
                && items.Count < normalized.PageSize;
                i++)
            {
                items.Add(sortedItems[i]);
            }
            return new PortalPageResult<T>(
                items, sortedItems.Count,
                normalized.Page, normalized.PageSize);
        }

        private static PortalResult<T> Fail<T>(
            PortalErrorCode code, string correlationId) =>
            PortalResult<T>.Fail(code, correlationId);

        private DateTime NowUtc()
        {
            DateTime now = _utcNow();
            return now.Kind == DateTimeKind.Utc
                ? now
                : now.ToUniversalTime();
        }

        private static string NormalizeCorrelation(
            string? correlationId) =>
            string.IsNullOrWhiteSpace(correlationId)
                ? "corr-" + Guid.NewGuid().ToString("N")
                : correlationId.Trim();

        /// <summary>
        /// حمولة قياسية مهربة الأجزاء: إعادة إرسال حرفية
        /// تطابق، وأي تعديل محتوى يختلف ولو بالمفتاح نفسه.
        /// مفتاح التتبع ووقت الطلب خارجها عمدًا.
        /// </summary>
        private static string Canonical(params string?[] fields)
        {
            var escaped = new string[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                escaped[i] = Uri.EscapeDataString(
                    (fields[i] ?? string.Empty).Trim());
            return string.Join("|", escaped);
        }

        private static string DecimalCanonical(decimal value)
        {
            // إزالة أصفار كسرية زائدة: 1500.0 و1500.00 حمولة
            // واحدة، فلا يتعارض إرسالان بالمبلغ نفسه.
            string fixed28 = value.ToString(
                "F28", CultureInfo.InvariantCulture);
            return fixed28.TrimEnd('0').TrimEnd('.');
        }
    }
}
