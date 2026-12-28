// خطة 4 — مهمتا 76 و77: مخزن بوابة EF فوق DbContext عام —
// SQLite حاليًا وPostgreSQL (Npgsql) بعد القطع بنفس الكود،
// لأن المزوّد يُحقن من خارج هذه الطبقة ولا سلسلة اتصال ولا
// سرّ هنا. هذا هو الموضع الوحيد الذي يرى قاعدة البيانات؛
// البوابة والموبايل يعرفان PortalApiService وDTOs فقط.
//
// ضمانات المخزن:
// - كل استعلام مفلتر بالشركة والنطاق في شرطه نفسه.
// - دفعة الكتابة (سجل + عدم تكرار + تدقيق) معاملة واحدة؛
//   القيد الفريد لعدم التكرار يحوّل أي سباق متزامن إلى
//   PortalStoreConflictException بلا سجل ثانٍ.
// - التدقيق إلحاقي بسلسلة بصمات وتسلسل لكل شركة؛ على
//   PostgreSQL يُؤخذ قفل استشاري معاملي (advisory xact lock)
//   بمفتاح الشركة حتى لا تتفرع السلسلة بين نسخ API، وعلى
//   غيره بوابة عملية واحدة (Semaphore) داخل النسخة.
// - لا حذف ولا تعديل لأسطر تدقيق أو عدم تكرار من هنا.
// - بطاقة تصويت الاتحاد تُحفظ في معاملة الدفعة نفسها؛
//   المفتاح المركب (قرار × وحدة) هو الحارس الأخير ضد
//   بطاقتين لوحدة واحدة ولو بمفتاحي عدم تكرار مختلفين.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>تنفيذ IPortalStore فوق EF بمزوّد محقون من الخارج.</summary>
    public sealed class EfPortalStore : IPortalStore
    {
        private readonly Func<DbContext> _contextFactory;
        private readonly SemaphoreSlim _auditGate = new(1, 1);

        public EfPortalStore(Func<DbContext> contextFactory)
        {
            _contextFactory = contextFactory
                ?? throw new ArgumentNullException(
                    nameof(contextFactory));
        }

        // ---------- عدم التكرار والكتابة الذرية ----------

        public async Task<PortalIdempotencyRecord?>
            FindIdempotencyAsync(
                PortalIdempotencyScope scope,
                CancellationToken cancellationToken = default)
        {
            if (scope == null || !scope.IsValid) return null;
            using DbContext db = _contextFactory();
            Plan4PortalIdempotencyEntity? entity = await db
                .Set<Plan4PortalIdempotencyEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.TenantKey == scope.TenantKey.Trim()
                    && x.PrincipalId == scope.PrincipalId.Trim()
                    && x.Operation == scope.Operation.Trim()
                    && x.Key == scope.Key.Trim(),
                    cancellationToken).ConfigureAwait(false);
            return entity == null ? null : ToRecord(entity);
        }

        public async Task CommitWriteAsync(
            PortalWriteBatch batch,
            CancellationToken cancellationToken = default)
        {
            if (batch == null)
                throw new ArgumentNullException(nameof(batch));
            await _auditGate.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                using DbContext db = _contextFactory();
                await using var transaction = await db.Database
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);
                await LockTenantAuditAsync(
                    db, batch.Audit.TenantKey, cancellationToken)
                    .ConfigureAwait(false);

                if (batch.ClientRequest != null)
                    db.Set<Plan4PortalClientRequestEntity>().Add(
                        ToEntity(batch.ClientRequest,
                            batch.Audit.TenantKey,
                            batch.ClientRequestClientId ?? string.Empty,
                            batch.Audit.PrincipalId));
                if (batch.PaymentNotification != null)
                    db.Set<Plan4PortalPaymentNotificationEntity>().Add(
                        ToEntity(batch.PaymentNotification,
                            batch.Audit.TenantKey,
                            batch.PaymentClientId ?? string.Empty,
                            batch.Audit.PrincipalId));
                if (batch.MaintenanceRequest != null)
                    db.Set<Plan4PortalMaintenanceRequestEntity>().Add(
                        ToEntity(batch.MaintenanceRequest,
                            batch.Audit.TenantKey,
                            batch.MaintenanceUnionId ?? string.Empty,
                            batch.Audit.PrincipalId));
                if (batch.UnionVote != null)
                {
                    // بطاقة الاتحاد التشغيلية في قاعدة المضيف
                    // نفسها؛ غياب كيانها من النموذج تعارض صريح
                    // لا تصويت صامت بلا بطاقة.
                    if (db.Model.FindEntityType(
                            typeof(Plan4OwnersResolutionBallot))
                        == null)
                        throw new PortalStoreConflictException(
                            "كيان بطاقة التصويت غير موجود في نموذج المضيف.");
                    db.Set<Plan4OwnersResolutionBallot>().Add(
                        new Plan4OwnersResolutionBallot
                        {
                            ResolutionId =
                                batch.UnionVote.ResolutionNumericId,
                            UnitId = batch.UnionVote.UnitNumericId,
                            Choice = batch.UnionVote.Choice switch
                            {
                                PortalVoteChoice.Approve =>
                                    Plan4OwnersBallotChoice.For,
                                PortalVoteChoice.Reject =>
                                    Plan4OwnersBallotChoice.Against,
                                _ => Plan4OwnersBallotChoice.Abstain
                            }
                        });
                }

                // سجل منتهي الحفظ أو فاشل سابق يُستبدل في
                // المعاملة نفسها، وإلا اصطدمت إعادة التنفيذ
                // المشروعة بالقيد الفريد إلى الأبد. سجل حي
                // مكتمل يبقى فيصطدم ويُرفض كما يجب.
                PortalIdempotencyScope scope = batch.Idempotency.Scope;
                Plan4PortalIdempotencyEntity? prior = await db
                    .Set<Plan4PortalIdempotencyEntity>()
                    .FirstOrDefaultAsync(x =>
                        x.TenantKey == scope.TenantKey
                        && x.PrincipalId == scope.PrincipalId
                        && x.Operation == scope.Operation
                        && x.Key == scope.Key,
                        cancellationToken).ConfigureAwait(false);
                if (prior != null
                    && (prior.ExpiresAtUtc
                            <= batch.Idempotency.CreatedAtUtc
                        || prior.State == (int)PortalIdempotencyState
                            .Failed))
                {
                    db.Set<Plan4PortalIdempotencyEntity>().Remove(prior);
                    await db.SaveChangesAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                db.Set<Plan4PortalIdempotencyEntity>().Add(
                    ToEntity(batch.Idempotency));
                db.Set<Plan4PortalAuditEntity>().Add(
                    await NextAuditEntityAsync(
                        db, batch.Audit, cancellationToken)
                        .ConfigureAwait(false));

                try
                {
                    await db.SaveChangesAsync(cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (DbUpdateException ex)
                {
                    await transaction.RollbackAsync(
                        CancellationToken.None).ConfigureAwait(false);
                    throw new PortalStoreConflictException(
                        "تعارض حفظ متزامن في مخزن البوابة: "
                        + ex.GetType().Name);
                }
            }
            finally
            {
                _auditGate.Release();
            }
        }

        // ---------- التدقيق ----------

        public async Task AppendAuditAsync(
            PortalAuditAppend audit,
            CancellationToken cancellationToken = default)
        {
            if (audit == null)
                throw new ArgumentNullException(nameof(audit));
            await _auditGate.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                using DbContext db = _contextFactory();
                await using var transaction = await db.Database
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);
                await LockTenantAuditAsync(
                    db, audit.TenantKey, cancellationToken)
                    .ConfigureAwait(false);
                db.Set<Plan4PortalAuditEntity>().Add(
                    await NextAuditEntityAsync(
                        db, audit, cancellationToken)
                        .ConfigureAwait(false));
                try
                {
                    await db.SaveChangesAsync(cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (DbUpdateException ex)
                {
                    await transaction.RollbackAsync(
                        CancellationToken.None).ConfigureAwait(false);
                    throw new PortalStoreConflictException(
                        "تعارض إلحاق تدقيق متزامن: "
                        + ex.GetType().Name);
                }
            }
            finally
            {
                _auditGate.Release();
            }
        }

        public async Task<IReadOnlyList<PortalAuditEntryDto>>
            ListAuditAsync(
                string tenantKey, int take,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalAuditEntity> rows = await db
                .Set<Plan4PortalAuditEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim())
                .OrderBy(x => x.Sequence)
                .Take(Math.Clamp(take, 1, 1000))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        /// <summary>
        /// قفل سلسلة تدقيق الشركة على PostgreSQL فقط؛ على
        /// SQLite تكفي بوابة العملية مع معاملة الكتابة.
        /// </summary>
        private static async Task LockTenantAuditAsync(
            DbContext db, string tenantKey,
            CancellationToken cancellationToken)
        {
            string provider = db.Database.ProviderName ?? string.Empty;
            if (!provider.Contains(
                    "Npgsql", StringComparison.OrdinalIgnoreCase))
                return;
            await RawSqlGateway.RunAsync(db,
                "SELECT pg_advisory_xact_lock(hashtext({0}))",
                new object[] { "plan4-portal-audit:" + tenantKey },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task<Plan4PortalAuditEntity>
            NextAuditEntityAsync(
                DbContext db, PortalAuditAppend audit,
                CancellationToken cancellationToken)
        {
            Plan4PortalAuditEntity? last = await db
                .Set<Plan4PortalAuditEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == audit.TenantKey)
                .OrderByDescending(x => x.Sequence)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            var dto = new PortalAuditEntryDto
            {
                Sequence = (last?.Sequence ?? 0) + 1,
                AtUtc = audit.AtUtc,
                PrincipalId = audit.PrincipalId,
                PrincipalKind = audit.PrincipalKind,
                Operation = audit.Operation,
                ResourceKind = audit.ResourceKind,
                Action = audit.Action,
                ClientId = audit.ClientId,
                UnionId = audit.UnionId,
                UnitId = audit.UnitId,
                ResourceId = audit.ResourceId,
                Allowed = audit.Allowed,
                ErrorCode = audit.ErrorCode,
                IsIdempotentReplay = audit.IsIdempotentReplay,
                CorrelationId = audit.CorrelationId,
                PreviousHash = last?.Hash ?? string.Empty
            };
            string hash = PortalApiService.ComputeAuditHash(
                dto.PreviousHash, dto);
            return new Plan4PortalAuditEntity
            {
                Id = NewId("AUD"),
                TenantKey = audit.TenantKey,
                Sequence = dto.Sequence,
                AtUtc = audit.AtUtc,
                PrincipalId = audit.PrincipalId,
                PrincipalKind = (int)audit.PrincipalKind,
                Operation = audit.Operation,
                ResourceKind = (int)audit.ResourceKind,
                Action = (int)audit.Action,
                ClientId = audit.ClientId,
                UnionId = audit.UnionId,
                UnitId = audit.UnitId,
                ResourceId = audit.ResourceId,
                Allowed = audit.Allowed,
                ErrorCode = (int)audit.ErrorCode,
                IsIdempotentReplay = audit.IsIdempotentReplay,
                CorrelationId = audit.CorrelationId,
                PreviousHash = dto.PreviousHash,
                Hash = hash
            };
        }

        // ---------- قراءات مفلترة بالنطاق ----------

        public async Task<IReadOnlyList<PortalClientRequestDto>>
            ListClientRequestsAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalClientRequestEntity> rows = await db
                .Set<Plan4PortalClientRequestEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.ClientId == clientId.Trim())
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        public async Task<PortalClientRequestDto?> GetClientRequestAsync(
            string tenantKey, string clientId, string requestId,
            CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            Plan4PortalClientRequestEntity? row = await db
                .Set<Plan4PortalClientRequestEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.TenantKey == tenantKey.Trim()
                    && x.ClientId == clientId.Trim()
                    && x.Id == requestId.Trim(),
                    cancellationToken).ConfigureAwait(false);
            return row == null ? null : ToDto(row);
        }

        public async Task<IReadOnlyList<PortalPaymentNotificationDto>>
            ListPaymentNotificationsAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalPaymentNotificationEntity> rows = await db
                .Set<Plan4PortalPaymentNotificationEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.ClientId == clientId.Trim())
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        public async Task<PortalPaymentNotificationDto?>
            GetPaymentNotificationAsync(
                string tenantKey, string clientId,
                string notificationId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            Plan4PortalPaymentNotificationEntity? row = await db
                .Set<Plan4PortalPaymentNotificationEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.TenantKey == tenantKey.Trim()
                    && x.ClientId == clientId.Trim()
                    && x.Id == notificationId.Trim(),
                    cancellationToken).ConfigureAwait(false);
            return row == null ? null : ToDto(row);
        }

        public async Task<IReadOnlyList<PortalMaintenanceRequestDto>>
            ListMaintenanceRequestsAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalMaintenanceRequestEntity> rows = await db
                .Set<Plan4PortalMaintenanceRequestEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.UnionId == unionId.Trim()
                    && x.UnitId == unitId.Trim())
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        public async Task<PortalMaintenanceRequestDto?>
            GetMaintenanceRequestAsync(
                string tenantKey, string unionId, string unitId,
                string maintenanceRequestId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            Plan4PortalMaintenanceRequestEntity? row = await db
                .Set<Plan4PortalMaintenanceRequestEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.TenantKey == tenantKey.Trim()
                    && x.UnionId == unionId.Trim()
                    && x.UnitId == unitId.Trim()
                    && x.Id == maintenanceRequestId.Trim(),
                    cancellationToken).ConfigureAwait(false);
            return row == null ? null : ToDto(row);
        }

        public async Task<IReadOnlyList<PortalDocumentDto>>
            ListDocumentsAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalDocumentEntity> rows = await db
                .Set<Plan4PortalDocumentEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.ClientId == clientId.Trim())
                .OrderByDescending(x => x.UploadedAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        public async Task<PortalStoredDocument?> GetDocumentAsync(
            string tenantKey, string documentId,
            CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            Plan4PortalDocumentEntity? row = await db
                .Set<Plan4PortalDocumentEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.TenantKey == tenantKey.Trim()
                    && x.Id == documentId.Trim(),
                    cancellationToken).ConfigureAwait(false);
            return row == null
                ? null
                : new PortalStoredDocument(
                    row.TenantKey, row.ClientId, ToDto(row),
                    row.StorageKey);
        }

        // ---------- نشر مكتبي: مستند ومنحة ----------
        // مسارا المكتب الداخليان لنشر مستند لعميل وحفظ منحة
        // وصول؛ لا يصلهما عميل البوابة عبر PortalApiService.

        /// <summary>نشر مستند لعميل بعينه (مفتاح تخزين معتم لا مسار).</summary>
        public async Task SaveDocumentAsync(
            string tenantKey, string clientId, string storageKey,
            PortalDocumentDto document,
            CancellationToken cancellationToken = default)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));
            using DbContext db = _contextFactory();
            db.Set<Plan4PortalDocumentEntity>().Add(
                new Plan4PortalDocumentEntity
                {
                    Id = document.DocumentId,
                    TenantKey = tenantKey.Trim(),
                    ClientId = clientId.Trim(),
                    Title = document.Title,
                    Kind = document.Kind,
                    ContentType = document.ContentType,
                    SizeBytes = document.SizeBytes,
                    StorageKey = storageKey.Trim(),
                    UploadedAtUtc = document.UploadedAtUtc,
                    ExpiresAtUtc = document.ExpiresAtUtc,
                    RowVersion = 1
                });
            await db.SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<PortalAnnouncementDto>>
            ListAnnouncementsAsync(
                string tenantKey, string unionId,
                CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalAnnouncementEntity> rows = await db
                .Set<Plan4PortalAnnouncementEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.UnionId == unionId.Trim())
                .OrderByDescending(x => x.PublishedAtUtc)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(ToDto).ToList();
        }

        /// <summary>نشر إعلان اتحاد (فعل مكتب/مجلس داخلي).</summary>
        public async Task SaveAnnouncementAsync(
            string tenantKey, string unionId,
            PortalAnnouncementDto announcement,
            CancellationToken cancellationToken = default)
        {
            if (announcement == null)
                throw new ArgumentNullException(nameof(announcement));
            using DbContext db = _contextFactory();
            db.Set<Plan4PortalAnnouncementEntity>().Add(
                new Plan4PortalAnnouncementEntity
                {
                    Id = announcement.AnnouncementId,
                    TenantKey = tenantKey.Trim(),
                    UnionId = unionId.Trim(),
                    Title = announcement.Title,
                    Body = announcement.Body,
                    PublishedAtUtc = announcement.PublishedAtUtc,
                    ExpiresAtUtc = announcement.ExpiresAtUtc,
                    RowVersion = 1
                });
            await db.SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>حفظ منحة وصول كما سيقرأها مضيف المصادقة لاحقًا.</summary>
        public async Task SaveGrantAsync(
            PortalGrant grant,
            CancellationToken cancellationToken = default)
        {
            if (grant == null)
                throw new ArgumentNullException(nameof(grant));
            using DbContext db = _contextFactory();
            db.Set<Plan4PortalGrantEntity>().Add(
                new Plan4PortalGrantEntity
                {
                    Id = grant.GrantId,
                    TenantKey = grant.TenantKey.Trim(),
                    PrincipalId = grant.PrincipalId.Trim(),
                    PrincipalKind = (int)grant.PrincipalKind,
                    ClientId = grant.ClientId,
                    UnionId = grant.UnionId,
                    UnitId = grant.UnitId,
                    Permissions = (long)grant.Permissions,
                    IssuedAtUtc = grant.IssuedAtUtc,
                    ExpiresAtUtc = grant.ExpiresAtUtc,
                    RevokedAtUtc = grant.RevokedAtUtc,
                    RowVersion = 1
                });
            await db.SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>منح فاعل داخل شركته فقط، لبناء جلسته عند الدخول.</summary>
        public async Task<IReadOnlyList<PortalGrant>> ListGrantsAsync(
            string tenantKey, string principalId,
            CancellationToken cancellationToken = default)
        {
            using DbContext db = _contextFactory();
            List<Plan4PortalGrantEntity> rows = await db
                .Set<Plan4PortalGrantEntity>()
                .AsNoTracking()
                .Where(x => x.TenantKey == tenantKey.Trim()
                    && x.PrincipalId == principalId.Trim())
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.Select(x => new PortalGrant
            {
                GrantId = x.Id,
                TenantKey = x.TenantKey,
                PrincipalId = x.PrincipalId,
                PrincipalKind = (PortalPrincipalKind)x.PrincipalKind,
                ClientId = x.ClientId,
                UnionId = x.UnionId,
                UnitId = x.UnitId,
                Permissions = (PortalPermission)x.Permissions,
                IssuedAtUtc = x.IssuedAtUtc,
                ExpiresAtUtc = x.ExpiresAtUtc,
                RevokedAtUtc = x.RevokedAtUtc
            }).ToList();
        }

        // ---------- تحويلات ----------

        private static string NewId(string prefix) =>
            prefix + "-" + Guid.NewGuid().ToString("N")[..24];

        private static PortalIdempotencyRecord ToRecord(
            Plan4PortalIdempotencyEntity x) => new()
            {
                Scope = new PortalIdempotencyScope
                {
                    TenantKey = x.TenantKey,
                    PrincipalId = x.PrincipalId,
                    Operation = x.Operation,
                    Key = x.Key
                },
                Fingerprint = x.Fingerprint,
                State = (PortalIdempotencyState)x.State,
                ResultReference = x.ResultReference,
                CreatedAtUtc = x.CreatedAtUtc,
                CompletedAtUtc = x.CompletedAtUtc,
                ExpiresAtUtc = x.ExpiresAtUtc
            };

        private static Plan4PortalIdempotencyEntity ToEntity(
            PortalIdempotencyRecord record) => new()
            {
                Id = NewId("IDM"),
                TenantKey = record.Scope.TenantKey,
                PrincipalId = record.Scope.PrincipalId,
                Operation = record.Scope.Operation,
                Key = record.Scope.Key,
                Fingerprint = record.Fingerprint,
                State = (int)record.State,
                ResultReference = record.ResultReference,
                CreatedAtUtc = record.CreatedAtUtc,
                CompletedAtUtc = record.CompletedAtUtc,
                ExpiresAtUtc = record.ExpiresAtUtc
            };

        private static Plan4PortalClientRequestEntity ToEntity(
            PortalClientRequestDto dto, string tenantKey,
            string clientId, string principalId) => new()
            {
                Id = dto.RequestId,
                TenantKey = tenantKey,
                ClientId = clientId,
                PrincipalId = principalId,
                Category = (int)dto.Category,
                Subject = dto.Subject,
                Body = dto.Body,
                Status = (int)dto.Status,
                OfficeReply = dto.OfficeReply,
                CreatedAtUtc = dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc,
                RowVersion = 1
            };

        private static PortalClientRequestDto ToDto(
            Plan4PortalClientRequestEntity x) => new()
            {
                RequestId = x.Id,
                Category = (PortalClientRequestCategory)x.Category,
                Subject = x.Subject,
                Body = x.Body,
                Status = (PortalClientRequestStatus)x.Status,
                OfficeReply = x.OfficeReply,
                CreatedAtUtc = x.CreatedAtUtc,
                UpdatedAtUtc = x.UpdatedAtUtc
            };

        private static Plan4PortalPaymentNotificationEntity ToEntity(
            PortalPaymentNotificationDto dto, string tenantKey,
            string clientId, string principalId) => new()
            {
                Id = dto.NotificationId,
                TenantKey = tenantKey,
                ClientId = clientId,
                PrincipalId = principalId,
                Amount = dto.Amount,
                Currency = dto.Currency,
                PaidOn = DateOnly.FromDateTime(dto.PaidOn),
                Method = dto.Method,
                Reference = dto.Reference,
                Status = (int)dto.Status,
                CreatedAtUtc = dto.CreatedAtUtc,
                RowVersion = 1
            };

        private static PortalPaymentNotificationDto ToDto(
            Plan4PortalPaymentNotificationEntity x) => new()
            {
                NotificationId = x.Id,
                Amount = x.Amount,
                Currency = x.Currency,
                PaidOn = x.PaidOn.ToDateTime(TimeOnly.MinValue),
                Method = x.Method,
                Reference = x.Reference,
                Status = (PortalPaymentNotificationStatus)x.Status,
                CreatedAtUtc = x.CreatedAtUtc
            };

        private static Plan4PortalMaintenanceRequestEntity ToEntity(
            PortalMaintenanceRequestDto dto, string tenantKey,
            string unionId, string principalId) => new()
            {
                Id = dto.MaintenanceRequestId,
                TenantKey = tenantKey,
                UnionId = unionId,
                UnitId = dto.UnitId,
                PrincipalId = principalId,
                Title = dto.Title,
                Description = dto.Description,
                Priority = (int)dto.Priority,
                Status = (int)dto.Status,
                LatestNote = dto.LatestNote,
                CreatedAtUtc = dto.CreatedAtUtc,
                UpdatedAtUtc = dto.UpdatedAtUtc,
                RowVersion = 1
            };

        private static PortalMaintenanceRequestDto ToDto(
            Plan4PortalMaintenanceRequestEntity x) => new()
            {
                MaintenanceRequestId = x.Id,
                UnitId = x.UnitId,
                Title = x.Title,
                Description = x.Description,
                Priority = (PortalMaintenancePriority)x.Priority,
                Status = (PortalMaintenanceStatus)x.Status,
                LatestNote = x.LatestNote,
                CreatedAtUtc = x.CreatedAtUtc,
                UpdatedAtUtc = x.UpdatedAtUtc,
                ConcurrencyToken = "v" + x.RowVersion.ToString(
                    System.Globalization.CultureInfo.InvariantCulture)
            };

        private static PortalDocumentDto ToDto(
            Plan4PortalDocumentEntity x) => new()
            {
                DocumentId = x.Id,
                Title = x.Title,
                Kind = x.Kind,
                ContentType = x.ContentType,
                SizeBytes = x.SizeBytes,
                UploadedAtUtc = x.UploadedAtUtc,
                ExpiresAtUtc = x.ExpiresAtUtc
            };

        private static PortalAnnouncementDto ToDto(
            Plan4PortalAnnouncementEntity x) => new()
            {
                AnnouncementId = x.Id,
                Title = x.Title,
                Body = x.Body,
                PublishedAtUtc = DateTime.SpecifyKind(
                    x.PublishedAtUtc, DateTimeKind.Utc),
                ExpiresAtUtc = x.ExpiresAtUtc.HasValue
                    ? DateTime.SpecifyKind(
                        x.ExpiresAtUtc.Value, DateTimeKind.Utc)
                    : null
            };

        private static PortalAuditEntryDto ToDto(
            Plan4PortalAuditEntity x) => new()
            {
            Sequence = x.Sequence,
            // SQLite يعيد DateTime بلا Kind؛ كل أوقات البوابة
            // UTC بالعقد، وتثبيتها هنا يحفظ بصمة السلسلة.
            AtUtc = DateTime.SpecifyKind(x.AtUtc, DateTimeKind.Utc),
            PrincipalId = x.PrincipalId,
            PrincipalKind = (PortalPrincipalKind)x.PrincipalKind,
            Operation = x.Operation,
            ResourceKind = (PortalResourceKind)x.ResourceKind,
            Action = (PortalAction)x.Action,
            ClientId = x.ClientId,
            UnionId = x.UnionId,
            UnitId = x.UnitId,
            ResourceId = x.ResourceId,
            Allowed = x.Allowed,
            ErrorCode = (PortalErrorCode)x.ErrorCode,
            IsIdempotentReplay = x.IsIdempotentReplay,
            CorrelationId = x.CorrelationId,
            PreviousHash = x.PreviousHash,
            Hash = x.Hash
        };
    }
}
