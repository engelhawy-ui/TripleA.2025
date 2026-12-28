// خطة 4 — مهمة 77: واجهة بوابة العميل/المالك/الاتحاد
// والموبايل فوق PortalApiService: «سجلاتي فقط» بالتصميم لا
// بالانضباط — لا توجد هنا طريقة تقبل معرّف عميل أو وحدة من
// الشاشة؛ النطاق يُشتق من منح جلسة الفاعل نفسه، فتغيير
// معرّف في واجهة أو رابط لا يفتح ملف غيرك لأن الواجهة لا
// تستطيع أصلًا طلبه. الإنفاذ الأخير يبقى في الخدمة
// (صلاحية صفية + تدقيق + عدم تكرار) حتى لو عُبث بالعميل.
//
// حدود صريحة: هذا عقد عميل برمجي (facade) لأي واجهة ويب أو
// موبايل لاحقة، لا تطبيق موبايل ولا شاشات ولا شبكة في هذه
// الموجة؛ مفاتيح عدم التكرار والتتبع تُولَّد هنا لكل إرسال
// ويعيدها المتصل عند إعادة المحاولة نفسها.

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>
    /// عميل بوابة/موبايل لفاعل واحد مسجل الدخول. يختار
    /// نطاقه من منحه النشطة (أو نطاقًا محددًا من منحه إن
    /// تعددت)، وكل طرقه بلا معرّفات نطاق من الخارج.
    /// </summary>
    public sealed class PortalMobileClient
    {
        private readonly PortalApiService _api;
        private readonly PortalPrincipal _principal;
        private readonly Func<DateTime> _utcNow;

        public PortalMobileClient(
            PortalApiService api, PortalPrincipal principal,
            string? selectedClientId = null,
            string? selectedUnionId = null,
            string? selectedUnitId = null,
            Func<DateTime>? utcNow = null)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _principal = principal
                ?? throw new ArgumentNullException(nameof(principal));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            DateTime now = _utcNow();
            List<PortalGrant> active = (_principal.Grants
                    ?? Array.Empty<PortalGrant>())
                .Where(g => g.IsActiveAt(now)
                    && string.Equals(g.TenantKey,
                        _principal.TenantKey, StringComparison.Ordinal)
                    && string.Equals(g.PrincipalId,
                        _principal.PrincipalId,
                        StringComparison.Ordinal))
                .ToList();
            ClientId = Pick(active
                .Where(g => g.PrincipalKind
                    == PortalPrincipalKind.Client)
                .Select(g => g.ClientId), selectedClientId);
            PortalGrant? unionGrant = active.FirstOrDefault(g =>
                g.PrincipalKind == PortalPrincipalKind.UnionMember
                && (selectedUnionId == null
                    || string.Equals(g.UnionId, selectedUnionId,
                        StringComparison.Ordinal))
                && (selectedUnitId == null
                    || string.Equals(g.UnitId, selectedUnitId,
                        StringComparison.Ordinal)));
            UnionId = unionGrant?.UnionId;
            UnitId = unionGrant?.UnitId;
        }

        /// <summary>عميل الجلسة المشتق من المنح، أو null لغير العميل.</summary>
        public string? ClientId { get; }

        /// <summary>اتحاد الجلسة المشتق من المنح، أو null لغير العضو.</summary>
        public string? UnionId { get; }

        /// <summary>وحدة الجلسة المشتقة من المنح، أو null لغير العضو.</summary>
        public string? UnitId { get; }

        private static string? Pick(
            IEnumerable<string?> candidates, string? selected)
        {
            List<string> ids = candidates
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (selected != null)
                return ids.Contains(selected.Trim(),
                        StringComparer.Ordinal)
                    ? selected.Trim()
                    : null;
            return ids.Count == 1 ? ids[0] : null;
        }

        // ---------- بوابة العميل ----------

        public Task<PortalResult<PortalClientHomeDto>> MyHomeAsync(
            CancellationToken cancellationToken = default) =>
            _api.GetClientHomeAsync(
                _principal, ClientId, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<
            PortalPageResult<PortalStatementLineDto>>> MyStatementAsync(
                PortalPageRequest? page = null,
                CancellationToken cancellationToken = default) =>
            _api.GetClientStatementAsync(
                _principal, ClientId, page, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<PortalPageResult<PortalDocumentDto>>>
            MyDocumentsAsync(
                PortalPageRequest? page = null,
                CancellationToken cancellationToken = default) =>
            _api.ListDocumentsAsync(
                _principal, ClientId, page, NewCorrelation(),
                cancellationToken);

        /// <summary>
        /// تذكرة تنزيل مستند بمعرّفه المعتم؛ الخدمة تتحقق أن
        /// المستند لعميل الجلسة نفسه وإلا «غير موجود».
        /// </summary>
        public Task<PortalResult<PortalDocumentTicket>>
            DownloadDocumentAsync(
                string documentId,
                CancellationToken cancellationToken = default) =>
            _api.RequestDocumentDownloadAsync(
                _principal, documentId, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<
            PortalPageResult<PortalClientRequestDto>>> MyRequestsAsync(
                PortalPageRequest? page = null,
                CancellationToken cancellationToken = default) =>
            _api.ListClientRequestsAsync(
                _principal, ClientId, page, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<
            PortalPageResult<PortalPaymentNotificationDto>>>
            MyPaymentsAsync(
                PortalPageRequest? page = null,
                CancellationToken cancellationToken = default) =>
            _api.ListPaymentNotificationsAsync(
                _principal, ClientId, page, NewCorrelation(),
                cancellationToken);

        /// <summary>
        /// إرسال طلب للمكتب. مفتاح عدم التكرار اختياري من
        /// المتصل لإعادة المحاولة نفسها؛ بلا مفتاح يُولَّد
        /// جديد فكل ضغطة مقصودة طلب مستقل.
        /// </summary>
        public Task<PortalResult<PortalClientRequestDto>>
            SubmitRequestAsync(
                PortalClientRequestCategory category, string subject,
                string body, string? idempotencyKey = null,
                CancellationToken cancellationToken = default) =>
            _api.SubmitClientRequestAsync(_principal,
                new SubmitClientRequestCommand
                {
                    ClientId = ClientId ?? string.Empty,
                    Category = category,
                    Subject = subject,
                    Body = body,
                    IdempotencyKey = idempotencyKey ?? NewKey(),
                    CorrelationId = NewCorrelation(),
                    RequestedAtUtc = _utcNow()
                }, cancellationToken);

        /// <summary>إشعار دفع للتحقق فقط؛ لا يغيّر رصيدًا.</summary>
        public Task<PortalResult<PortalPaymentNotificationDto>>
            NotifyPaymentAsync(
                decimal amount, string currency, DateTime paidOn,
                string method, string? reference = null,
                string? idempotencyKey = null,
                CancellationToken cancellationToken = default) =>
            _api.NotifyPaymentAsync(_principal,
                new NotifyClientPaymentCommand
                {
                    ClientId = ClientId ?? string.Empty,
                    Amount = amount,
                    Currency = currency,
                    PaidOn = paidOn,
                    Method = method,
                    Reference = reference,
                    IdempotencyKey = idempotencyKey ?? NewKey(),
                    CorrelationId = NewCorrelation(),
                    RequestedAtUtc = _utcNow()
                }, cancellationToken);

        // ---------- بوابة الاتحاد ----------

        public Task<PortalResult<PortalUnionHomeDto>> MyUnionHomeAsync(
            CancellationToken cancellationToken = default) =>
            _api.GetUnionHomeAsync(
                _principal, UnionId, UnitId, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<
            PortalPageResult<PortalMaintenanceRequestDto>>>
            MyMaintenanceAsync(
                PortalPageRequest? page = null,
                CancellationToken cancellationToken = default) =>
            _api.ListMaintenanceRequestsAsync(
                _principal, UnionId, UnitId, page, NewCorrelation(),
                cancellationToken);

        public Task<PortalResult<PortalMaintenanceRequestDto>>
            SubmitMaintenanceAsync(
                string title, string description,
                PortalMaintenancePriority priority =
                    PortalMaintenancePriority.Normal,
                string? idempotencyKey = null,
                CancellationToken cancellationToken = default) =>
            _api.SubmitMaintenanceRequestAsync(_principal,
                new SubmitMaintenanceRequestCommand
                {
                    UnionId = UnionId ?? string.Empty,
                    UnitId = UnitId ?? string.Empty,
                    Title = title,
                    Description = description,
                    Priority = priority,
                    IdempotencyKey = idempotencyKey ?? NewKey(),
                    CorrelationId = NewCorrelation(),
                    RequestedAtUtc = _utcNow()
                }, cancellationToken);

        private static string NewKey() =>
            Guid.NewGuid().ToString("N");

        private static string NewCorrelation() =>
            Guid.NewGuid().ToString("N");
    }
}
