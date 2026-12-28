// خطة 4 — مهمتا 76 و77 (موجة ثانية): ربط قراءة البوابة
// وحوكمة الاتحاد بخدمات التشغيل الحقيقية فوق قاعدة المكتب.
//
// حدود صريحة:
// - نسخة المضيف الواحدة تخدم شركة واحدة وقاعدة واحدة:
//   TenantKey وCompanyId يُحقنان عند الإنشاء، وأي طلب بشركة
//   أخرى يُردّ فارغًا/غير موجود ولا يقرأ صفًا واحدًا. تعدد
//   الشركات لاحقًا نسخ مضيف منفصلة أو توجيه قبل هذه الطبقة،
//   لا فلترة ادعاء داخل قاعدة مشتركة بلا عمود شركة تشغيلي.
// - معرّفات البوابة: العميل برقمه الداخلي نصًا (كوده غير
//   فريد في النموذج فلا يصلح مفتاح نطاق)، والاتحاد بمفتاحه
//   النصي AssociationKey، والوحدة بكودها UnitCode داخل
//   اتحادها، والقرار والاجتماع برقميهما الداخليين نصًا.
// - رصيد العميل بتعريف البرنامج المعتمد نفسه
//   (FinancialSummaryService: وارد − مصروف/مشتريات/مرآة
//   أتعاب، بعد إزالة مكرر مرايا أوامر التغيير) ثم يُعكس
//   إشارته لعقد البوابة: الموجب مستحق على العميل. العملة
//   جنيه دائمًا لأن Transaction.Amount بالجنيه بالتعريف.
// - لا حقول حساسة تعبر: لا هاتف ولا رقم قومي ولا كلمة مرور
//   عميل ولا ملاحظات داخلية؛ الكشف بند وتاريخ ومبلغ فقط.
// - التصويت: القرار المطروح (Proposed) في اجتماع غير ملغي
//   وحده قابل للتصويت، وإغلاقه موعد اجتماعه المجدول (لا
//   عمود إغلاق مستقل في النموذج)، ورمز نسخته RowVersion
//   القرار والاجتماع معًا فأي تعديل صياغة يبطل الرمز القديم.
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>
    /// قراءة حساب وحوكمة اتحاد من جداول التشغيل نفسها عبر
    /// DbContext محقون (AppDbContext في المضيف الفعلي).
    /// </summary>
    public sealed class OperationalPortalAccountReadService
        : IPortalAccountReadService, IPortalUnionGovernanceService
    {
        private readonly Func<DbContext> _contextFactory;
        private readonly string _tenantKey;
        private readonly long _companyId;
        private readonly Func<DateTime> _utcNow;

        public OperationalPortalAccountReadService(
            Func<DbContext> contextFactory, string tenantKey,
            long companyId, Func<DateTime>? utcNow = null)
        {
            _contextFactory = contextFactory
                ?? throw new ArgumentNullException(
                    nameof(contextFactory));
            if (string.IsNullOrWhiteSpace(tenantKey))
                throw new ArgumentException(
                    "مفتاح شركة المضيف مطلوب.", nameof(tenantKey));
            _tenantKey = tenantKey.Trim();
            _companyId = companyId;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        private bool OwnTenant(string? tenantKey) =>
            string.Equals(
                tenantKey?.Trim(), _tenantKey,
                StringComparison.Ordinal);

        private DateTime NowUtc()
        {
            DateTime now = _utcNow();
            return now.Kind == DateTimeKind.Utc
                ? now
                : DateTime.SpecifyKind(now, DateTimeKind.Utc);
        }

        // ---------- بوابة العميل ----------

        public async Task<PortalClientHomeDto?> GetClientHomeAsync(
            string tenantKey, string clientId,
            CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey)
                || !int.TryParse(
                    clientId?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int id))
                return null;
            using DbContext db = _contextFactory();
            Client? client = await db.Set<Client>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.ID == id, cancellationToken)
                .ConfigureAwait(false);
            if (client == null) return null;
            List<Transaction> transactions =
                await LoadClientTransactionsAsync(
                    db, id, cancellationToken).ConfigureAwait(false);
            decimal signedBalance = -ClientBalance(transactions);
            int openRequests = await db
                .Set<Plan4PortalClientRequestEntity>()
                .AsNoTracking()
                .CountAsync(
                    r => r.TenantKey == _tenantKey
                        && r.ClientId == id.ToString(
                            CultureInfo.InvariantCulture)
                        && r.Status
                            != (int)PortalClientRequestStatus.Closed,
                    cancellationToken).ConfigureAwait(false);
            return new PortalClientHomeDto
            {
                ClientId = id.ToString(CultureInfo.InvariantCulture),
                ClientCode = client.ClientCode,
                DisplayName = client.OwnerName,
                SignedBalance = signedBalance,
                Currency = "EGP",
                OutstandingDue = Math.Max(0m, signedBalance),
                // لا جدول استحقاقات عميل في النموذج؛ لا تاريخ
                // مخترع، والمستحق هو الرصيد المستحق نفسه.
                NextDueDate = null,
                OpenRequestsCount = openRequests,
                // الإعلانات اتحادية النطاق ولا تتبع قراءة لها؛
                // لا عدد مخترع في رأس العميل.
                UnreadAnnouncementsCount = 0,
                AsOfUtc = NowUtc()
            };
        }

        public async Task<IReadOnlyList<PortalScopedStatementLine>>
            GetStatementLinesAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey)
                || !int.TryParse(
                    clientId?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int id))
                return Array.Empty<PortalScopedStatementLine>();
            using DbContext db = _contextFactory();
            bool exists = await db.Set<Client>()
                .AsNoTracking()
                .AnyAsync(c => c.ID == id, cancellationToken)
                .ConfigureAwait(false);
            if (!exists)
                return Array.Empty<PortalScopedStatementLine>();
            List<Transaction> transactions =
                await LoadClientTransactionsAsync(
                    db, id, cancellationToken).ConfigureAwait(false);
            // أسطر الرصيد وحده بتعريف البرنامج: وارد خصمًا من
            // المستحق، ومصروف/مشتريات/مرآة أتعاب إضافة إليه.
            // أنواع الخزينة الداخلية لا تظهر في كشف العميل.
            var lines = new List<PortalScopedStatementLine>();
            decimal runningDue = 0m;
            foreach (Transaction t in transactions
                .Where(t => FinancialSummaryService
                        .IsClientBalanceCreditType(t.Type)
                    || FinancialSummaryService
                        .IsClientBalanceDebitType(t.Type))
                .OrderBy(t => t.Date).ThenBy(t => t.ID))
            {
                bool credit = FinancialSummaryService
                    .IsClientBalanceCreditType(t.Type);
                runningDue += credit ? -t.Amount : t.Amount;
                lines.Add(new PortalScopedStatementLine(
                    id.ToString(CultureInfo.InvariantCulture),
                    new PortalStatementLineDto
                    {
                        LineId = t.ID.ToString(
                            CultureInfo.InvariantCulture),
                        Date = t.Date,
                        Kind = KindLabel(t.Type),
                        Description = t.Item ?? string.Empty,
                        Amount = Math.Abs(t.Amount),
                        Currency = "EGP",
                        SignedBalanceAfter = runningDue
                    }));
            }
            return lines;
        }

        private static async Task<List<Transaction>>
            LoadClientTransactionsAsync(
                DbContext db, int clientId,
                CancellationToken cancellationToken)
        {
            List<Transaction> rows = await db.Set<Transaction>()
                .AsNoTracking()
                .Where(t => t.ClientId == clientId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return FinancialSummaryService
                .DeduplicateChangeOrderMirrors(rows);
        }

        private static decimal ClientBalance(
            IEnumerable<Transaction> transactions) =>
            transactions
                .Where(t => FinancialSummaryService
                    .IsClientBalanceCreditType(t.Type))
                .Sum(t => t.Amount)
            - transactions
                .Where(t => FinancialSummaryService
                    .IsClientBalanceDebitType(t.Type))
                .Sum(t => t.Amount);

        private static string KindLabel(TransactionType type)
        {
            switch (type)
            {
                case TransactionType.Income:
                    return "وارد";
                case TransactionType.Expense:
                    return "مصروف";
                case TransactionType.CostOfPurchase:
                    return "تكلفة مشتريات";
                case TransactionType.SupervisionFeeAccrual:
                    return "أتعاب إشراف مستحقة";
                default:
                    return "حركة";
            }
        }

        // ---------- بوابة الاتحاد: رأس الوحدة ----------

        public async Task<PortalUnionHomeDto?> GetUnionHomeAsync(
            string tenantKey, string unionId, string unitId,
            CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey)) return null;
            using DbContext db = _contextFactory();
            (Plan4OwnersAssociation? association,
                Plan4OwnersUnit? unit) =
                await FindUnionUnitAsync(
                    db, unionId, unitId, cancellationToken)
                    .ConfigureAwait(false);
            if (association == null || unit == null) return null;

            DateOnly today = DateOnly.FromDateTime(NowUtc());
            List<Plan4OwnersClaim> claims = await db
                .Set<Plan4OwnersClaim>()
                .AsNoTracking()
                .Where(c => c.AssociationId == association.Id
                    && c.UnitId == unit.Id && !c.IsCancelled)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            Dictionary<long, decimal> allocated =
                await AllocatedByClaimAsync(
                    db, claims.Select(c => c.Id).ToList(),
                    cancellationToken).ConfigureAwait(false);
            decimal signedBalance = 0m;
            decimal arrears = 0m;
            foreach (Plan4OwnersClaim claim in claims)
            {
                decimal remaining = claim.Amount
                    - allocated.GetValueOrDefault(claim.Id);
                if (remaining <= 0m) continue;
                signedBalance += remaining;
                if (claim.DueDate < today) arrears += remaining;
            }

            DateTime now = NowUtc();
            DateTime? nextMeeting = await db
                .Set<Plan4OwnersMeeting>()
                .AsNoTracking()
                .Where(m => m.AssociationId == association.Id
                    && m.Status
                        == Plan4OwnersMeetingStatus.NoticeSent
                    && m.ScheduledAtUtc >= now)
                .OrderBy(m => m.ScheduledAtUtc)
                .Select(m => (DateTime?)m.ScheduledAtUtc)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            int openMaintenance = await db
                .Set<Plan4PortalMaintenanceRequestEntity>()
                .AsNoTracking()
                .CountAsync(
                    r => r.TenantKey == _tenantKey
                        && r.UnionId == association.AssociationKey
                        && r.UnitId == unit.UnitCode
                        && r.Status
                            != (int)PortalMaintenanceStatus.Done
                        && r.Status
                            != (int)PortalMaintenanceStatus.Rejected,
                    cancellationToken).ConfigureAwait(false);

            return new PortalUnionHomeDto
            {
                UnionId = association.AssociationKey,
                UnionName = association.Name,
                UnitId = unit.UnitCode,
                UnitLabel = string.IsNullOrWhiteSpace(unit.UnitLabel)
                    ? unit.UnitCode
                    : unit.UnitLabel,
                SignedBalance = signedBalance,
                ArrearsAmount = arrears,
                Currency = "EGP",
                NextMeetingAtUtc = nextMeeting.HasValue
                    ? DateTime.SpecifyKind(
                        nextMeeting.Value, DateTimeKind.Utc)
                    : null,
                OpenMaintenanceCount = openMaintenance,
                AsOfUtc = now
            };
        }

        private async Task<Dictionary<long, decimal>>
            AllocatedByClaimAsync(
                DbContext db, List<long> claimIds,
                CancellationToken cancellationToken)
        {
            if (claimIds.Count == 0)
                return new Dictionary<long, decimal>();
            var rows = await db
                .Set<Plan4OwnersReceiptAllocation>()
                .AsNoTracking()
                .Where(a => claimIds.Contains(a.ClaimId)
                    && !a.IsReversed)
                .GroupBy(a => a.ClaimId)
                .Select(g => new
                {
                    ClaimId = g.Key,
                    Total = g.Sum(a => a.Amount)
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.ToDictionary(r => r.ClaimId, r => r.Total);
        }

        private async Task<(Plan4OwnersAssociation?,
            Plan4OwnersUnit?)> FindUnionUnitAsync(
                DbContext db, string? unionId, string? unitId,
                CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(unionId)
                || string.IsNullOrWhiteSpace(unitId))
                return (null, null);
            string unionKey = unionId.Trim();
            string unitCode = unitId.Trim();
            Plan4OwnersAssociation? association = await db
                .Set<Plan4OwnersAssociation>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    a => a.CompanyId == _companyId
                        && a.AssociationKey == unionKey
                        && a.IsActive,
                    cancellationToken).ConfigureAwait(false);
            if (association == null) return (null, null);
            Plan4OwnersUnit? unit = await db
                .Set<Plan4OwnersUnit>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    u => u.AssociationId == association.Id
                        && u.UnitCode == unitCode,
                    cancellationToken).ConfigureAwait(false);
            return (association, unit);
        }

        // ---------- حوكمة الاتحاد: اجتماعات وقرارات وتصويت ----------

        public async Task<IReadOnlyList<PortalMeetingDto>>
            ListMeetingsAsync(
                string tenantKey, string unionId,
                CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey))
                return Array.Empty<PortalMeetingDto>();
            using DbContext db = _contextFactory();
            Plan4OwnersAssociation? association =
                await FindAssociationAsync(
                    db, unionId, cancellationToken)
                    .ConfigureAwait(false);
            if (association == null)
                return Array.Empty<PortalMeetingDto>();
            // المعلن للأعضاء وحده: أُرسلت دعوته أو انعقد؛
            // المسودة والملغي لا يظهران في البوابة.
            List<Plan4OwnersMeeting> meetings = await db
                .Set<Plan4OwnersMeeting>()
                .AsNoTracking()
                .Include(m => m.AgendaItems)
                .Where(m => m.AssociationId == association.Id
                    && (m.Status
                            == Plan4OwnersMeetingStatus.NoticeSent
                        || m.Status
                            == Plan4OwnersMeetingStatus.Held
                        || m.Status
                            == Plan4OwnersMeetingStatus.Postponed))
                .OrderBy(m => m.ScheduledAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return meetings.Select(m => new PortalMeetingDto
            {
                MeetingId = m.Id.ToString(
                    CultureInfo.InvariantCulture),
                Title = m.Title,
                StartsAtUtc = DateTime.SpecifyKind(
                    m.ScheduledAtUtc, DateTimeKind.Utc),
                Location = m.Location,
                Agenda = m.AgendaItems.Count == 0
                    ? null
                    : string.Join("\n", m.AgendaItems
                        .OrderBy(a => a.SortOrder)
                        .Select(a => a.ItemText))
            }).ToList();
        }

        public async Task<IReadOnlyList<PortalResolutionDto>>
            ListResolutionsAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey))
                return Array.Empty<PortalResolutionDto>();
            using DbContext db = _contextFactory();
            (Plan4OwnersAssociation? association,
                Plan4OwnersUnit? unit) =
                await FindUnionUnitAsync(
                    db, unionId, unitId, cancellationToken)
                    .ConfigureAwait(false);
            if (association == null || unit == null)
                return Array.Empty<PortalResolutionDto>();
            List<(Plan4OwnersResolution Resolution,
                Plan4OwnersMeeting Meeting)> open =
                await LoadOpenResolutionsAsync(
                    db, association.Id, cancellationToken)
                    .ConfigureAwait(false);
            HashSet<long> voted = await VotedResolutionIdsAsync(
                db, unit.Id, open.Select(x => x.Resolution.Id)
                    .ToList(), cancellationToken)
                .ConfigureAwait(false);
            return open.Select(x => ToDto(
                x.Resolution, x.Meeting,
                voted.Contains(x.Resolution.Id))).ToList();
        }

        public async Task<PortalResolutionDto?> GetResolutionAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId,
            CancellationToken cancellationToken = default)
        {
            if (!OwnTenant(tenantKey)
                || !long.TryParse(
                    resolutionId?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out long id))
                return null;
            using DbContext db = _contextFactory();
            (Plan4OwnersAssociation? association,
                Plan4OwnersUnit? unit) =
                await FindUnionUnitAsync(
                    db, unionId, unitId, cancellationToken)
                    .ConfigureAwait(false);
            if (association == null || unit == null) return null;
            (Plan4OwnersResolution? resolution,
                Plan4OwnersMeeting? meeting) =
                await LoadResolutionAsync(
                    db, association.Id, id, cancellationToken)
                    .ConfigureAwait(false);
            if (resolution == null || meeting == null) return null;
            bool voted = await db
                .Set<Plan4OwnersResolutionBallot>()
                .AsNoTracking()
                .AnyAsync(
                    b => b.ResolutionId == id && b.UnitId == unit.Id,
                    cancellationToken).ConfigureAwait(false);
            return ToDto(resolution, meeting, voted);
        }

        public async Task<PortalVoteValidation> ValidateVoteAsync(
            string tenantKey, string unionId, string unitId,
            string resolutionId, string concurrencyToken,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            PortalVoteValidation NotFound() => new()
            {
                ErrorCode = PortalErrorCode.NotFound
            };
            if (!OwnTenant(tenantKey)
                || !long.TryParse(
                    resolutionId?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out long id))
                return NotFound();
            using DbContext db = _contextFactory();
            (Plan4OwnersAssociation? association,
                Plan4OwnersUnit? unit) =
                await FindUnionUnitAsync(
                    db, unionId, unitId, cancellationToken)
                    .ConfigureAwait(false);
            if (association == null || unit == null)
                return NotFound();
            (Plan4OwnersResolution? resolution,
                Plan4OwnersMeeting? meeting) =
                await LoadResolutionAsync(
                    db, association.Id, id, cancellationToken)
                    .ConfigureAwait(false);
            if (resolution == null || meeting == null)
                return NotFound();
            // قرار غير مطروح أو اجتماع ملغي كغير الموجود.
            if (resolution.Status
                    != Plan4OwnersResolutionStatus.Proposed
                || meeting.Status
                    == Plan4OwnersMeetingStatus.Cancelled)
                return NotFound();
            if (!unit.IsEligibleToVote)
                return new PortalVoteValidation
                {
                    ErrorCode = PortalErrorCode.Forbidden
                };
            DateTime closes = DateTime.SpecifyKind(
                meeting.ScheduledAtUtc, DateTimeKind.Utc);
            if (closes <= nowUtc)
                return new PortalVoteValidation
                {
                    ErrorCode = PortalErrorCode.Conflict
                };
            if (!string.Equals(
                    concurrencyToken?.Trim(),
                    ConcurrencyToken(resolution, meeting),
                    StringComparison.Ordinal))
                return new PortalVoteValidation
                {
                    ErrorCode = PortalErrorCode.Conflict
                };
            bool alreadyVoted = await db
                .Set<Plan4OwnersResolutionBallot>()
                .AsNoTracking()
                .AnyAsync(
                    b => b.ResolutionId == id && b.UnitId == unit.Id,
                    cancellationToken).ConfigureAwait(false);
            if (alreadyVoted)
                return new PortalVoteValidation
                {
                    ErrorCode = PortalErrorCode.Conflict
                };
            return new PortalVoteValidation
            {
                ErrorCode = PortalErrorCode.None,
                Resolution = ToDto(resolution, meeting, false),
                ResolutionNumericId = resolution.Id,
                UnitNumericId = unit.Id
            };
        }

        private async Task<Plan4OwnersAssociation?>
            FindAssociationAsync(
                DbContext db, string? unionId,
                CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(unionId)) return null;
            string unionKey = unionId.Trim();
            return await db.Set<Plan4OwnersAssociation>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    a => a.CompanyId == _companyId
                        && a.AssociationKey == unionKey
                        && a.IsActive,
                    cancellationToken).ConfigureAwait(false);
        }

        private static async Task<List<(Plan4OwnersResolution,
            Plan4OwnersMeeting)>> LoadOpenResolutionsAsync(
                DbContext db, long associationId,
                CancellationToken cancellationToken)
        {
            var rows = await db.Set<Plan4OwnersResolution>()
                .AsNoTracking()
                .Join(
                    db.Set<Plan4OwnersMeeting>().AsNoTracking(),
                    r => r.MeetingId, m => m.Id,
                    (r, m) => new { Resolution = r, Meeting = m })
                .Where(x => x.Meeting.AssociationId == associationId
                    && x.Resolution.Status
                        == Plan4OwnersResolutionStatus.Proposed
                    && x.Meeting.Status
                        != Plan4OwnersMeetingStatus.Cancelled)
                .OrderBy(x => x.Meeting.ScheduledAtUtc)
                .ThenBy(x => x.Resolution.Id)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows
                .Select(x => (x.Resolution, x.Meeting)).ToList();
        }

        private static async Task<(Plan4OwnersResolution?,
            Plan4OwnersMeeting?)> LoadResolutionAsync(
                DbContext db, long associationId, long resolutionId,
                CancellationToken cancellationToken)
        {
            var row = await db.Set<Plan4OwnersResolution>()
                .AsNoTracking()
                .Join(
                    db.Set<Plan4OwnersMeeting>().AsNoTracking(),
                    r => r.MeetingId, m => m.Id,
                    (r, m) => new { Resolution = r, Meeting = m })
                .Where(x => x.Resolution.Id == resolutionId
                    && x.Meeting.AssociationId == associationId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            return row == null
                ? (null, null)
                : (row.Resolution, row.Meeting);
        }

        private static async Task<HashSet<long>>
            VotedResolutionIdsAsync(
                DbContext db, long unitId, List<long> resolutionIds,
                CancellationToken cancellationToken)
        {
            if (resolutionIds.Count == 0) return new HashSet<long>();
            List<long> voted = await db
                .Set<Plan4OwnersResolutionBallot>()
                .AsNoTracking()
                .Where(b => b.UnitId == unitId
                    && resolutionIds.Contains(b.ResolutionId))
                .Select(b => b.ResolutionId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return voted.ToHashSet();
        }

        private static string ConcurrencyToken(
            Plan4OwnersResolution resolution,
            Plan4OwnersMeeting meeting) =>
            "r" + resolution.RowVersion.ToString(
                CultureInfo.InvariantCulture)
            + "-m" + meeting.RowVersion.ToString(
                CultureInfo.InvariantCulture);

        private static PortalResolutionDto ToDto(
            Plan4OwnersResolution resolution,
            Plan4OwnersMeeting meeting, bool unitHasVoted) => new()
            {
                ResolutionId = resolution.Id.ToString(
                    CultureInfo.InvariantCulture),
                Title = resolution.Title,
                Text = resolution.ResolutionText,
                VotingClosesAtUtc = DateTime.SpecifyKind(
                    meeting.ScheduledAtUtc, DateTimeKind.Utc),
                UnitHasVoted = unitHasVoted,
                ConcurrencyToken =
                    ConcurrencyToken(resolution, meeting)
            };
    }
}
