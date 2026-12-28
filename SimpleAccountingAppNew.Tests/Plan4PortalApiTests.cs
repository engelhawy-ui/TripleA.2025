using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهمتا 76 و77: API بوابة منفصل فوق مخزن EF
    /// (SQLite في الذاكرة هنا، ونفس الكود على PostgreSQL
    /// بعد القطع) — صلاحيات صفية، تدقيق بسلسلة بصمات، عدم
    /// تكرار محفوظ، وواجهة موبايل «سجلاتي فقط». بيانات
    /// وهمية بالكامل وبلا شبكة ولا AppDbContext.
    /// </summary>
    public class Plan4PortalApiTests : IDisposable
    {
        private const string Tenant = "office-1";
        private static readonly DateTime Now =
            new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<PortalTestDbContext> _options;
        private readonly EfPortalStore _store;
        private readonly PortalApiService _api;

        private sealed class PortalTestDbContext : DbContext
        {
            public PortalTestDbContext(
                DbContextOptions<PortalTestDbContext> options)
                : base(options)
            {
            }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder) =>
                modelBuilder.ConfigurePlan4PortalEntities();
        }

        /// <summary>
        /// خدمة قراءة حساب «مسرّبة» عمدًا: تعيد أسطر العميلين
        /// معًا مهما طُلب، ليثبت أن API يعيد الفلترة بنطاقه.
        /// </summary>
        private sealed class LeakyAccountReadService
            : IPortalAccountReadService
        {
            public Task<PortalClientHomeDto?> GetClientHomeAsync(
                string tenantKey, string clientId,
                CancellationToken cancellationToken = default) =>
                Task.FromResult<PortalClientHomeDto?>(
                    new PortalClientHomeDto
                    {
                        ClientId = clientId,
                        ClientCode = clientId,
                        DisplayName = "عميل " + clientId,
                        SignedBalance = 100m,
                        Currency = "EGP",
                        AsOfUtc = Now
                    });

            public Task<IReadOnlyList<PortalScopedStatementLine>>
                GetStatementLinesAsync(
                    string tenantKey, string clientId,
                    CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<PortalScopedStatementLine>>(
                    new[]
                    {
                        new PortalScopedStatementLine("C-A",
                            Line("L-A", "سطر العميل الأول")),
                        new PortalScopedStatementLine("C-B",
                            Line("L-B", "سطر العميل الثاني السري"))
                    });

            public Task<PortalUnionHomeDto?> GetUnionHomeAsync(
                string tenantKey, string unionId, string unitId,
                CancellationToken cancellationToken = default) =>
                Task.FromResult<PortalUnionHomeDto?>(
                    new PortalUnionHomeDto
                    {
                        UnionId = unionId,
                        UnionName = "اتحاد وهمي",
                        UnitId = unitId,
                        UnitLabel = unitId,
                        Currency = "EGP",
                        AsOfUtc = Now
                    });

            private static PortalStatementLineDto Line(
                string id, string description) => new()
                {
                    LineId = id,
                    Date = Now.Date,
                    Kind = "Fee",
                    Description = description,
                    Amount = 50m,
                    Currency = "EGP",
                    SignedBalanceAfter = 50m
                };
        }

        public Plan4PortalApiTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<PortalTestDbContext>()
                .UseSqlite(_connection)
                .Options;
            using (var context = new PortalTestDbContext(_options))
                context.Database.EnsureCreated();
            _store = new EfPortalStore(
                () => new PortalTestDbContext(_options));
            _api = new PortalApiService(
                _store, new LeakyAccountReadService(), () => Now);
        }

        public void Dispose() => _connection.Dispose();

        // ---------- مساعدات ----------

        private static PortalGrant ClientGrant(
            string principalId, string clientId) => new()
            {
                GrantId = "G-" + principalId,
                TenantKey = Tenant,
                PrincipalId = principalId,
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = clientId,
                Permissions = PortalPermission.ReadOwnClientFile
                    | PortalPermission.ReadOwnStatement
                    | PortalPermission.DownloadOwnDocuments
                    | PortalPermission.SubmitClientRequest
                    | PortalPermission.NotifyPayment,
                IssuedAtUtc = Now.AddDays(-1)
            };

        private static PortalPrincipal Client(
            string principalId, string clientId) => new()
            {
                PrincipalId = principalId,
                TenantKey = Tenant,
                Kind = PortalPrincipalKind.Client,
                SessionId = "S-" + principalId,
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4),
                Grants = new[] { ClientGrant(principalId, clientId) }
            };

        private static PortalPrincipal Member(
            string principalId, string unionId, string unitId) => new()
            {
                PrincipalId = principalId,
                TenantKey = Tenant,
                Kind = PortalPrincipalKind.UnionMember,
                SessionId = "S-" + principalId,
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4),
                Grants = new[]
                {
                    new PortalGrant
                    {
                        GrantId = "G-" + principalId,
                        TenantKey = Tenant,
                        PrincipalId = principalId,
                        PrincipalKind = PortalPrincipalKind.UnionMember,
                        UnionId = unionId,
                        UnitId = unitId,
                        Permissions = PortalPermission.ReadOwnUnit
                            | PortalPermission
                                .SubmitMaintenanceRequest,
                        IssuedAtUtc = Now.AddDays(-1)
                    }
                }
            };

        private static PortalPrincipal OfficeManager() => new()
        {
            PrincipalId = "office-1",
            TenantKey = Tenant,
            Kind = PortalPrincipalKind.OfficeUser,
            OfficeRole = PortalOfficeRole.Manager,
            SessionId = "S-office",
            AuthenticatedAtUtc = Now.AddHours(-1),
            SessionExpiresAtUtc = Now.AddHours(4)
        };

        private static SubmitClientRequestCommand Request(
            string clientId, string key, string body = "أحتاج كشفًا") =>
            new()
            {
                ClientId = clientId,
                Category = PortalClientRequestCategory.StatementQuestion,
                Subject = "استفسار",
                Body = body,
                IdempotencyKey = key,
                CorrelationId = "corr-" + key,
                RequestedAtUtc = Now
            };

        private static NotifyClientPaymentCommand Payment(
            string clientId, string key, decimal amount = 500m) => new()
            {
                ClientId = clientId,
                Amount = amount,
                Currency = "EGP",
                PaidOn = Now.Date,
                Method = "تحويل بنكي",
                Reference = "REF-1",
                IdempotencyKey = key,
                CorrelationId = "corr-" + key,
                RequestedAtUtc = Now
            };

        private async Task SeedDocumentAsync(
            string clientId, string documentId)
        {
            await _store.SaveDocumentAsync(
                Tenant, clientId, "opaque-" + documentId,
                new PortalDocumentDto
                {
                    DocumentId = documentId,
                    Title = "مستند " + documentId,
                    Kind = "Statement",
                    ContentType = "application/pdf",
                    SizeBytes = 1024,
                    UploadedAtUtc = Now.AddDays(-1)
                });
        }

        // ---------- تسرب بين عميلين ----------

        [Fact]
        public async Task TwoClients_NeverSeeEachOthersRecords()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            PortalPrincipal b = Client("user-b", "C-B");
            await SeedDocumentAsync("C-A", "DOC-A");
            await SeedDocumentAsync("C-B", "DOC-B");
            Assert.True((await _api.SubmitClientRequestAsync(
                a, Request("C-A", "key-a-0001"))).Success);
            Assert.True((await _api.SubmitClientRequestAsync(
                b, Request("C-B", "key-b-0001"))).Success);
            Assert.True((await _api.NotifyPaymentAsync(
                b, Payment("C-B", "pay-b-0001"))).Success);

            // كل محاولة وصول لنطاق العميل الآخر: «غير موجود»
            // لا «ممنوع»، فلا يتسرب وجود السجل أصلًا.
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.GetClientHomeAsync(a, "C-B")).ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.GetClientStatementAsync(a, "C-B"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.ListDocumentsAsync(a, "C-B")).ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.ListClientRequestsAsync(a, "C-B"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.ListPaymentNotificationsAsync(a, "C-B"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.RequestDocumentDownloadAsync(a, "DOC-B"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.SubmitClientRequestAsync(
                    a, Request("C-B", "key-a-0002"))).ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.NotifyPaymentAsync(
                    a, Payment("C-B", "pay-a-0002"))).ErrorCode);

            // وقوائم A نفسها لا تحمل إلا سجلاته.
            var myRequests = await _api.ListClientRequestsAsync(a, "C-A");
            Assert.True(myRequests.Success);
            Assert.Single(myRequests.Value!.Items);
            var myPayments =
                await _api.ListPaymentNotificationsAsync(a, "C-A");
            Assert.True(myPayments.Success);
            Assert.Empty(myPayments.Value!.Items);
            var myDocs = await _api.ListDocumentsAsync(a, "C-A");
            Assert.True(myDocs.Success);
            Assert.Equal("DOC-A",
                Assert.Single(myDocs.Value!.Items).DocumentId);
            var ticket =
                await _api.RequestDocumentDownloadAsync(a, "DOC-A");
            Assert.True(ticket.Success);
            Assert.Equal("DOC-A", ticket.Value!.DocumentId);
            Assert.True(ticket.Value.ExpiresAtUtc > Now);
        }

        [Fact]
        public async Task Statement_RefiltersLinesFromReadService()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            var statement = await _api.GetClientStatementAsync(a, "C-A");
            Assert.True(statement.Success);
            PortalStatementLineDto line =
                Assert.Single(statement.Value!.Items);
            Assert.Equal("L-A", line.LineId);
            Assert.DoesNotContain(statement.Value.Items,
                l => l.Description.Contains("السري"));
        }

        [Fact]
        public async Task UnionMember_SeesOnlyOwnUnit()
        {
            PortalPrincipal member = Member("member-1", "U-1", "UNIT-1");
            PortalPrincipal other = Member("member-2", "U-1", "UNIT-2");
            var submit = await _api.SubmitMaintenanceRequestAsync(
                member, new SubmitMaintenanceRequestCommand
                {
                    UnionId = "U-1",
                    UnitId = "UNIT-1",
                    Title = "تسريب",
                    Description = "تسريب في الحمام",
                    IdempotencyKey = "mnt-000001",
                    CorrelationId = "corr-mnt-1",
                    RequestedAtUtc = Now
                });
            Assert.True(submit.Success);

            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.GetUnionHomeAsync(
                    member, "U-1", "UNIT-2")).ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.ListMaintenanceRequestsAsync(
                    member, "U-1", "UNIT-2")).ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                (await _api.ListMaintenanceRequestsAsync(
                    member, "U-OTHER", "UNIT-1")).ErrorCode);

            var mine = await _api.ListMaintenanceRequestsAsync(
                member, "U-1", "UNIT-1");
            Assert.True(mine.Success);
            Assert.Single(mine.Value!.Items);
            var others = await _api.ListMaintenanceRequestsAsync(
                other, "U-1", "UNIT-2");
            Assert.True(others.Success);
            Assert.Empty(others.Value!.Items);
            Assert.True((await _api.GetUnionHomeAsync(
                member, "U-1", "UNIT-1")).Success);
        }

        // ---------- عدم التكرار المحفوظ ----------

        [Fact]
        public async Task Idempotency_ReplayConflictAndIsolation()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            PortalPrincipal b = Client("user-b", "C-B");

            var first = await _api.SubmitClientRequestAsync(
                a, Request("C-A", "same-key-01"));
            Assert.True(first.Success);
            Assert.False(first.IsIdempotentReplay);

            var replay = await _api.SubmitClientRequestAsync(
                a, Request("C-A", "same-key-01"));
            Assert.True(replay.Success);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(first.Value!.RequestId,
                replay.Value!.RequestId);

            // نفس المفتاح بحمولة مختلفة: تعارض بلا تنفيذ.
            var conflict = await _api.SubmitClientRequestAsync(
                a, Request("C-A", "same-key-01", "نص مختلف تمامًا"));
            Assert.False(conflict.Success);
            Assert.Equal(PortalErrorCode.DuplicateRequest,
                conflict.ErrorCode);

            // نفس المفتاح لفاعل آخر: نطاق مستقل تمامًا.
            var other = await _api.SubmitClientRequestAsync(
                b, Request("C-B", "same-key-01"));
            Assert.True(other.Success);
            Assert.NotEqual(first.Value.RequestId,
                other.Value!.RequestId);

            var mine = await _api.ListClientRequestsAsync(a, "C-A");
            Assert.Single(mine.Value!.Items);
        }

        [Fact]
        public async Task Payment_StaysPendingAndReplaysOnce()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            var first = await _api.NotifyPaymentAsync(
                a, Payment("C-A", "pay-key-01"));
            Assert.True(first.Success);
            Assert.Equal(
                PortalPaymentNotificationStatus.PendingVerification,
                first.Value!.Status);
            var replay = await _api.NotifyPaymentAsync(
                a, Payment("C-A", "pay-key-01"));
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(first.Value.NotificationId,
                replay.Value!.NotificationId);
            var mine =
                await _api.ListPaymentNotificationsAsync(a, "C-A");
            Assert.Single(mine.Value!.Items);
        }

        [Fact]
        public async Task Idempotency_ExpiredRecordExecutesAgain()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            var first = await _api.SubmitClientRequestAsync(
                a, Request("C-A", "expiry-key1"));
            Assert.True(first.Success);
            using (var context = new PortalTestDbContext(_options))
            {
                Plan4PortalIdempotencyEntity record = context
                    .Set<Plan4PortalIdempotencyEntity>().Single();
                record.ExpiresAtUtc = Now.AddHours(-1);
                context.SaveChanges();
            }
            // بعد انتهاء الحفظ: تنفيذ جديد حتى بحمولة مختلفة.
            var second = await _api.SubmitClientRequestAsync(
                a, Request("C-A", "expiry-key1", "طلب جديد بعد الانتهاء"));
            Assert.True(second.Success);
            Assert.False(second.IsIdempotentReplay);
            Assert.NotEqual(first.Value!.RequestId,
                second.Value!.RequestId);
        }

        [Fact]
        public async Task RevokedGrant_BlocksReplayToo()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            Assert.True((await _api.SubmitClientRequestAsync(
                a, Request("C-A", "revoke-key1"))).Success);
            PortalPrincipal revoked = a with
            {
                Grants = new[]
                {
                    ClientGrant("user-a", "C-A") with
                    {
                        RevokedAtUtc = Now.AddMinutes(-1)
                    }
                }
            };
            var replay = await _api.SubmitClientRequestAsync(
                revoked, Request("C-A", "revoke-key1"));
            Assert.False(replay.Success);
            Assert.Equal(PortalErrorCode.Forbidden, replay.ErrorCode);
        }

        // ---------- التدقيق ----------

        [Fact]
        public async Task Audit_RecordsAllowDenyWriteReplay_ChainVerifies()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            await _api.GetClientHomeAsync(a, "C-A");
            await _api.GetClientHomeAsync(a, "C-B");
            await _api.SubmitClientRequestAsync(
                a, Request("C-A", "audit-key1", "نص سري لا يُدقَّق"));
            await _api.SubmitClientRequestAsync(
                a, Request("C-A", "audit-key1", "نص سري لا يُدقَّق"));

            // العميل نفسه لا يرى سجل التدقيق.
            Assert.False((await _api.GetAuditTrailAsync(a)).Success);

            var trail = await _api.GetAuditTrailAsync(OfficeManager());
            Assert.True(trail.Success);
            IReadOnlyList<PortalAuditEntryDto> entries = trail.Value!;
            Assert.Contains(entries, e => e.Allowed
                && e.Operation == PortalApiService.OpClientHome);
            Assert.Contains(entries, e => !e.Allowed
                && e.ErrorCode == PortalErrorCode.NotFound
                && e.ClientId == "C-B");
            Assert.Contains(entries, e => e.IsIdempotentReplay);
            Assert.True(PortalApiService.VerifyAuditChain(entries));
            // لا نص طلب في أي حقل تدقيق.
            Assert.DoesNotContain(entries, e =>
                (e.ResourceId ?? string.Empty).Contains("سري")
                || e.Operation.Contains("سري"));

            // عبث بسطر واحد يكسر السلسلة ظاهرًا.
            List<PortalAuditEntryDto> tampered = entries
                .Select((e, i) => i == 1
                    ? e with { Allowed = !e.Allowed }
                    : e)
                .ToList();
            Assert.False(PortalApiService.VerifyAuditChain(tampered));
        }

        // ---------- واجهة الموبايل ----------

        [Fact]
        public async Task MobileClient_OwnRecordsOnlyByDesign()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            PortalPrincipal b = Client("user-b", "C-B");
            await SeedDocumentAsync("C-A", "DOC-A");
            await SeedDocumentAsync("C-B", "DOC-B");
            var mobileA = new PortalMobileClient(_api, a, utcNow: () => Now);
            var mobileB = new PortalMobileClient(_api, b, utcNow: () => Now);
            Assert.Equal("C-A", mobileA.ClientId);
            Assert.Equal("C-B", mobileB.ClientId);

            Assert.True((await mobileA.SubmitRequestAsync(
                PortalClientRequestCategory.General, "موضوع", "نص",
                idempotencyKey: "mobile-key1")).Success);
            var replay = await mobileA.SubmitRequestAsync(
                PortalClientRequestCategory.General, "موضوع", "نص",
                idempotencyKey: "mobile-key1");
            Assert.True(replay.IsIdempotentReplay);

            var docsA = await mobileA.MyDocumentsAsync();
            Assert.Equal("DOC-A",
                Assert.Single(docsA.Value!.Items).DocumentId);
            Assert.Equal(PortalErrorCode.NotFound,
                (await mobileA.DownloadDocumentAsync("DOC-B"))
                    .ErrorCode);
            var requestsB = await mobileB.MyRequestsAsync();
            Assert.Empty(requestsB.Value!.Items);
            var statementA = await mobileA.MyStatementAsync();
            Assert.Equal("L-A",
                Assert.Single(statementA.Value!.Items).LineId);
            Assert.True((await mobileA.NotifyPaymentAsync(
                250m, "EGP", Now.Date, "محفظة",
                idempotencyKey: "mobile-pay1")).Success);
            Assert.Empty((await mobileB.MyPaymentsAsync())
                .Value!.Items);
        }

        [Fact]
        public void MobileClient_HasNoScopeParameterToAbuse()
        {
            // لا طريقة عامة تقبل معرّف عميل/اتحاد/وحدة من
            // الشاشة؛ النطاق من منح الجلسة فقط.
            foreach (MethodInfo method in typeof(PortalMobileClient)
                .GetMethods(BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.DeclaredOnly))
            {
                foreach (ParameterInfo parameter
                    in method.GetParameters())
                {
                    Assert.DoesNotContain(parameter.Name ?? string.Empty,
                        new[] { "clientId", "unionId", "unitId" });
                }
                Assert.DoesNotContain("DbContext",
                    method.ReturnType.FullName ?? string.Empty);
            }
            // وخدمة API نفسها لا تعرض DbContext في واجهتها.
            foreach (MethodInfo method in typeof(PortalApiService)
                .GetMethods(BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.DeclaredOnly))
            {
                Assert.DoesNotContain("DbContext",
                    method.ReturnType.FullName ?? string.Empty);
                Assert.All(method.GetParameters(), p =>
                    Assert.DoesNotContain("DbContext",
                        p.ParameterType.FullName ?? string.Empty));
            }
        }

        // ---------- المخزن والمنح ----------

        [Fact]
        public async Task Grants_RoundTripScopedByTenantAndPrincipal()
        {
            await _store.SaveGrantAsync(ClientGrant("user-a", "C-A"));
            await _store.SaveGrantAsync(ClientGrant("user-b", "C-B"));
            IReadOnlyList<PortalGrant> grants =
                await _store.ListGrantsAsync(Tenant, "user-a");
            PortalGrant grant = Assert.Single(grants);
            Assert.Equal("C-A", grant.ClientId);
            Assert.True(grant.IsActiveAt(Now));
            Assert.Empty(await _store.ListGrantsAsync(
                "other-tenant", "user-a"));
        }

        [Fact]
        public async Task Store_UniqueIdempotencyConstraintStopsSecondCommit()
        {
            PortalPrincipal a = Client("user-a", "C-A");
            Assert.True((await _api.SubmitClientRequestAsync(
                a, Request("C-A", "unique-key1"))).Success);
            // دفعة ثانية بنفس نطاق عدم التكرار مباشرة للمخزن:
            // القيد الفريد يرفضها ذريًا فلا سجل ثانٍ.
            var batch = new PortalWriteBatch
            {
                ClientRequest = new PortalClientRequestDto
                {
                    RequestId = "REQ-duplicate",
                    Subject = "مكرر",
                    Body = "مكرر",
                    CreatedAtUtc = Now,
                    UpdatedAtUtc = Now
                },
                ClientRequestClientId = "C-A",
                Idempotency = new PortalIdempotencyRecord
                {
                    Scope = new PortalIdempotencyScope
                    {
                        TenantKey = Tenant,
                        PrincipalId = "user-a",
                        Operation =
                            PortalApiService.OpSubmitClientRequest,
                        Key = "unique-key1"
                    },
                    Fingerprint = new string('a', 64),
                    State = PortalIdempotencyState.Completed,
                    ResultReference = "REQ-duplicate",
                    CreatedAtUtc = Now,
                    CompletedAtUtc = Now,
                    ExpiresAtUtc = Now.AddHours(24)
                },
                Audit = new PortalAuditAppend
                {
                    TenantKey = Tenant,
                    AtUtc = Now,
                    PrincipalId = "user-a",
                    PrincipalKind = PortalPrincipalKind.Client,
                    Operation = PortalApiService.OpSubmitClientRequest,
                    ResourceKind = PortalResourceKind.ClientRequest,
                    Action = PortalAction.Create,
                    ClientId = "C-A",
                    ResourceId = "REQ-duplicate",
                    Allowed = true,
                    CorrelationId = "corr-duplicate"
                }
            };
            await Assert.ThrowsAsync<PortalStoreConflictException>(
                () => _store.CommitWriteAsync(batch));
            var mine = await _api.ListClientRequestsAsync(a, "C-A");
            Assert.Single(mine.Value!.Items);
        }
    }
}
