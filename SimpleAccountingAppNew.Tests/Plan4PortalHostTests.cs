// Plan4PortalHostTests.cs
// [خطة 4 — موجة 4] اختبارات مضيف API البوابة الداخلي بلا
// شبكة: صلاحيات ونطاقات وعدم تكرار في الذاكرة وحدّ معدل
// وإلغاء جلسات، ببيانات اصطناعية وساعة قابلة للتحريك فقط.
using System;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4PortalHostTests
    {
        private static readonly DateTime Now =
            new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        private const PortalPermission ClientFull =
            PortalPermission.ReadOwnClientFile
            | PortalPermission.ReadOwnStatement
            | PortalPermission.DownloadOwnDocuments
            | PortalPermission.SubmitClientRequest
            | PortalPermission.NotifyPayment;

        private const PortalPermission MemberFull =
            PortalPermission.ReadOwnUnit
            | PortalPermission.ReadUnionAnnouncements
            | PortalPermission.ReadUnionMeetings
            | PortalPermission.CastVote
            | PortalPermission.SubmitMaintenanceRequest;

        private sealed class MutableClock
        {
            public DateTime Current { get; set; } = Now;
        }

        // ---------- بذور وفاعلون وأوامر ----------

        private static PortalHostSkeleton CreateHost(
            MutableClock? clock = null)
        {
            MutableClock effective = clock ?? new MutableClock();
            var host = new PortalHostSkeleton(
                utcNow: () => effective.Current);
            PortalInMemoryStore store = host.Store;
            store.SeedClientHome("office-1", new PortalClientHomeDto
            {
                ClientId = "C-1",
                ClientCode = "C-1",
                DisplayName = "عميل اختبار",
                SignedBalance = 5000m,
                Currency = "EGP",
                OutstandingDue = 5000m,
                AsOfUtc = Now
            });
            store.SeedClientHome("office-1", new PortalClientHomeDto
            {
                ClientId = "C-2",
                ClientCode = "C-2",
                DisplayName = "عميل آخر",
                SignedBalance = 9000m,
                Currency = "EGP",
                OutstandingDue = 9000m,
                AsOfUtc = Now
            });
            store.SeedStatementLine("office-1", "C-1",
                new PortalStatementLineDto
                {
                    LineId = "L-1",
                    Date = Now.AddDays(-20),
                    Kind = "Fee",
                    Description = "أتعاب",
                    Amount = 6000m,
                    Currency = "EGP",
                    SignedBalanceAfter = 6000m
                });
            store.SeedStatementLine("office-1", "C-1",
                new PortalStatementLineDto
                {
                    LineId = "L-2",
                    Date = Now.AddDays(-10),
                    Kind = "Payment",
                    Description = "دفعة",
                    Amount = 1000m,
                    Currency = "EGP",
                    SignedBalanceAfter = 5000m
                });
            store.SeedStatementLine("office-1", "C-1",
                new PortalStatementLineDto
                {
                    LineId = "L-3",
                    Date = Now.AddDays(-1),
                    Kind = "Note",
                    Description = "ملاحظة",
                    Amount = 0m,
                    Currency = "EGP",
                    SignedBalanceAfter = 5000m
                });
            store.SeedDueItem("office-1", "C-1", new PortalDueItemDto
            {
                DueItemId = "D-1",
                Label = "قسط",
                DueDate = Now.AddDays(15),
                Amount = 5000m,
                PaidAmount = 0m,
                Currency = "EGP"
            });
            store.SeedDocument("office-1", "C-1",
                new PortalDocumentDto
                {
                    DocumentId = "doc-1",
                    Title = "عقد",
                    Kind = "Contract",
                    ContentType = "application/pdf",
                    SizeBytes = 1024,
                    UploadedAtUtc = Now.AddDays(-2)
                });
            store.SeedDocument("office-1", "C-1",
                new PortalDocumentDto
                {
                    DocumentId = "doc-expired",
                    Title = "رابط قديم",
                    Kind = "Contract",
                    ContentType = "application/pdf",
                    SizeBytes = 512,
                    UploadedAtUtc = Now.AddDays(-30),
                    ExpiresAtUtc = Now.AddHours(-1)
                });
            store.SeedDocument("office-1", "C-2",
                new PortalDocumentDto
                {
                    DocumentId = "doc-2",
                    Title = "عقد آخر",
                    Kind = "Contract",
                    ContentType = "application/pdf",
                    SizeBytes = 2048,
                    UploadedAtUtc = Now.AddDays(-1)
                });

            store.SeedUnionHome("office-1", new PortalUnionHomeDto
            {
                UnionId = "U-1",
                UnionName = "اتحاد اختبار",
                UnitId = "unit-1",
                UnitLabel = "وحدة 1",
                SignedBalance = 1200m,
                ArrearsAmount = 1200m,
                Currency = "EGP",
                AsOfUtc = Now
            });
            store.SeedUnionHome("office-1", new PortalUnionHomeDto
            {
                UnionId = "U-1",
                UnionName = "اتحاد اختبار",
                UnitId = "unit-2",
                UnitLabel = "وحدة 2",
                SignedBalance = 0m,
                Currency = "EGP",
                AsOfUtc = Now
            });
            store.SeedUnionHome("office-1", new PortalUnionHomeDto
            {
                UnionId = "U-2",
                UnionName = "اتحاد آخر",
                UnitId = "unit-9",
                UnitLabel = "وحدة 9",
                Currency = "EGP",
                AsOfUtc = Now
            });
            store.SeedUnitClaim("office-1", "U-1", "unit-1",
                new PortalUnitClaimDto
                {
                    ClaimId = "CL-1",
                    Label = "صيانة شهرية",
                    FundKind = "Maintenance",
                    DueDate = Now.AddDays(-5),
                    Amount = 1200m,
                    PaidAmount = 0m,
                    Currency = "EGP"
                });
            store.SeedUnitReceipt("office-1", "U-1", "unit-1",
                new PortalUnionReceiptDto
                {
                    ReceiptId = "RC-1",
                    ReceiptNumber = "1001",
                    IssuedOn = Now.AddDays(-40),
                    Amount = 1200m,
                    Currency = "EGP",
                    FundKind = "Maintenance"
                });
            store.SeedAnnouncement("office-1", "U-1",
                new PortalAnnouncementDto
                {
                    AnnouncementId = "A-1",
                    Title = "اجتماع قادم",
                    Body = "نص الإعلان",
                    PublishedAtUtc = Now.AddDays(-1)
                });
            store.SeedAnnouncement("office-1", "U-2",
                new PortalAnnouncementDto
                {
                    AnnouncementId = "A-2",
                    Title = "إعلان اتحاد آخر",
                    Body = "نص آخر",
                    PublishedAtUtc = Now.AddDays(-1)
                });
            store.SeedMeeting("office-1", "U-1", new PortalMeetingDto
            {
                MeetingId = "M-1",
                Title = "جمعية عمومية",
                StartsAtUtc = Now.AddDays(7),
                Location = "المدخل",
                Agenda = "ميزانية"
            });
            store.SeedResolution("office-1", "U-1",
                new PortalResolutionDto
                {
                    ResolutionId = "R-1",
                    Title = "تجديد المصعد",
                    Text = "نص القرار",
                    VotingClosesAtUtc = Now.AddDays(1),
                    ConcurrencyToken = "v3"
                });
            store.SeedResolution("office-1", "U-1",
                new PortalResolutionDto
                {
                    ResolutionId = "R-2",
                    Title = "دهان الواجهة",
                    Text = "نص ثانٍ",
                    VotingClosesAtUtc = Now.AddDays(2),
                    ConcurrencyToken = "v1"
                });
            store.SeedResolution("office-1", "U-1",
                new PortalResolutionDto
                {
                    ResolutionId = "R-closed",
                    Title = "قرار مغلق",
                    Text = "نص مغلق",
                    VotingClosesAtUtc = Now.AddHours(-1),
                    ConcurrencyToken = "v1"
                });
            store.SeedMaintenanceRequest("office-1", "U-1",
                new PortalMaintenanceRequestDto
                {
                    MaintenanceRequestId = "MNT-seed",
                    UnitId = "unit-1",
                    Title = "تسريب",
                    Description = "تسريب قائم",
                    Status = PortalMaintenanceStatus.Open,
                    CreatedAtUtc = Now.AddDays(-1),
                    UpdatedAtUtc = Now.AddDays(-1),
                    ConcurrencyToken = "v2"
                });
            store.SeedMaintenanceRequest("office-1", "U-1",
                new PortalMaintenanceRequestDto
                {
                    MaintenanceRequestId = "MNT-other",
                    UnitId = "unit-2",
                    Title = "إضاءة",
                    Description = "لمبة مدخل",
                    Status = PortalMaintenanceStatus.Open,
                    CreatedAtUtc = Now.AddDays(-1),
                    UpdatedAtUtc = Now.AddDays(-1),
                    ConcurrencyToken = "v1"
                });
            return host;
        }

        private static PortalGrant ClientGrant(
            string clientId = "C-1",
            PortalPermission permissions = ClientFull,
            string principal = "client-user-1",
            DateTime? revoked = null) => new()
            {
                GrantId = "g-" + principal + "-" + clientId,
                TenantKey = "office-1",
                PrincipalId = principal,
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = clientId,
                Permissions = permissions,
                IssuedAtUtc = Now.AddDays(-1),
                RevokedAtUtc = revoked
            };

        private static PortalGrant MemberGrant(
            string unionId = "U-1", string unitId = "unit-1",
            PortalPermission permissions = MemberFull,
            string principal = "member-1") => new()
            {
                GrantId = "g-" + principal + "-" + unionId + "-" + unitId,
                TenantKey = "office-1",
                PrincipalId = principal,
                PrincipalKind = PortalPrincipalKind.UnionMember,
                UnionId = unionId,
                UnitId = unitId,
                Permissions = permissions,
                IssuedAtUtc = Now.AddDays(-1)
            };

        private static PortalPrincipal Client(
            params PortalGrant[] grants) =>
            ClientAt(Now, grants);

        private static PortalPrincipal ClientAt(
            DateTime at, params PortalGrant[] grants) => new()
            {
                PrincipalId = "client-user-1",
                TenantKey = "office-1",
                Kind = PortalPrincipalKind.Client,
                SessionId = "s-client",
                AuthenticatedAtUtc = at.AddHours(-1),
                SessionExpiresAtUtc = at.AddHours(4),
                RevocationVersion = 2,
                Grants = grants.Length > 0
                    ? grants
                    : new[] { ClientGrant() }
            };

        private static PortalPrincipal Client2() => new()
        {
            PrincipalId = "client-user-2",
            TenantKey = "office-1",
            Kind = PortalPrincipalKind.Client,
            SessionId = "s-client-2",
            AuthenticatedAtUtc = Now.AddHours(-1),
            SessionExpiresAtUtc = Now.AddHours(4),
            Grants = new[]
            {
                ClientGrant("C-2", principal: "client-user-2")
            }
        };

        private static PortalPrincipal Member(
            params PortalGrant[] grants) => new()
            {
                PrincipalId = "member-1",
                TenantKey = "office-1",
                Kind = PortalPrincipalKind.UnionMember,
                SessionId = "s-member",
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4),
                Grants = grants.Length > 0
                    ? grants
                    : new[] { MemberGrant() }
            };

        private static PortalPrincipal Member2() => new()
        {
            PrincipalId = "member-2",
            TenantKey = "office-1",
            Kind = PortalPrincipalKind.UnionMember,
            SessionId = "s-member-2",
            AuthenticatedAtUtc = Now.AddHours(-1),
            SessionExpiresAtUtc = Now.AddHours(4),
            Grants = new[]
            {
                MemberGrant(unitId: "unit-2", principal: "member-2")
            }
        };

        private static PortalPrincipal Board() => Member(MemberGrant(
            permissions: MemberFull | PortalPermission.ManageUnion));

        private static PortalPrincipal Office(
            PortalOfficeRole role, string tenant = "office-1") => new()
            {
                PrincipalId = "office-user-1",
                TenantKey = tenant,
                Kind = PortalPrincipalKind.OfficeUser,
                OfficeRole = role,
                SessionId = "s-office",
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4)
            };

        private static SubmitClientRequestCommand ClientRequest(
            string key = "req-20261227-0001",
            string clientId = "C-1", string subject = "نسخة عقد",
            string correlation = "corr-req-1") => new()
            {
                IdempotencyKey = key,
                CorrelationId = correlation,
                RequestedAtUtc = Now,
                ClientId = clientId,
                Category = PortalClientRequestCategory.DocumentRequest,
                Subject = subject,
                Body = "أرجو إرسال نسخة من العقد."
            };

        private static NotifyClientPaymentCommand Payment(
            string key = "pay-20261227-0001", decimal amount = 1500m,
            string correlation = "corr-pay-1") => new()
            {
                IdempotencyKey = key,
                CorrelationId = correlation,
                RequestedAtUtc = Now,
                ClientId = "C-1",
                Amount = amount,
                Currency = "EGP",
                PaidOn = Now.Date,
                Method = "تحويل بنكي",
                Reference = "REF-1"
            };

        private static SubmitMaintenanceRequestCommand Maintenance(
            string key = "mnt-20261227-0001",
            string unitId = "unit-1",
            string correlation = "corr-mnt-1") => new()
            {
                IdempotencyKey = key,
                CorrelationId = correlation,
                RequestedAtUtc = Now,
                UnionId = "U-1",
                UnitId = unitId,
                Title = "عطل مصعد",
                Description = "المصعد متوقف.",
                Priority = PortalMaintenancePriority.High
            };

        private static CastUnionVoteCommand Vote(
            string key = "vote-20261227-0001",
            string resolutionId = "R-1", string token = "v3",
            string unitId = "unit-1",
            string correlation = "corr-vote-1") => new()
            {
                IdempotencyKey = key,
                CorrelationId = correlation,
                RequestedAtUtc = Now,
                UnionId = "U-1",
                UnitId = unitId,
                ResolutionId = resolutionId,
                Choice = PortalVoteChoice.Approve,
                ConcurrencyToken = token
            };

        private static UpdateMaintenanceRequestCommand Update(
            string key, string id, string token,
            PortalMaintenanceStatus status =
                PortalMaintenanceStatus.Done,
            string correlation = "corr-upd-1") => new()
            {
                IdempotencyKey = key,
                CorrelationId = correlation,
                RequestedAtUtc = Now,
                UnionId = "U-1",
                MaintenanceRequestId = id,
                Status = status,
                Note = "تم الإصلاح",
                ConcurrencyToken = token
            };

        // ---------- طلب عميل وعدم تكراره ----------

        [Fact]
        public void SubmitClientRequest_ReplayReturnsSameRequestOnce()
        {
            PortalHostSkeleton host = CreateHost();

            PortalResult<PortalClientRequestDto> first =
                host.SubmitClientRequest(Client(), ClientRequest());
            PortalResult<PortalClientRequestDto> replay =
                host.SubmitClientRequest(Client(), ClientRequest(
                    correlation: "corr-req-retry"));

            Assert.True(first.Success);
            Assert.False(first.IsIdempotentReplay);
            Assert.True(replay.Success);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(first.Value!.RequestId,
                replay.Value!.RequestId);
            Assert.Equal("corr-req-retry", replay.CorrelationId);
            Assert.Equal(1, host.Store.ClientRequestCount);
            Assert.Equal(PortalClientRequestStatus.Open,
                first.Value.Status);
        }

        [Fact]
        public void SubmitClientRequest_SameKeyDifferentPayloadRejected()
        {
            PortalHostSkeleton host = CreateHost();
            Assert.True(host.SubmitClientRequest(
                Client(), ClientRequest()).Success);

            PortalResult<PortalClientRequestDto> conflict =
                host.SubmitClientRequest(Client(), ClientRequest(
                    subject: "موضوع مختلف"));

            Assert.False(conflict.Success);
            Assert.Equal(PortalErrorCode.DuplicateRequest,
                conflict.ErrorCode);
            Assert.Equal(1, host.Store.ClientRequestCount);
        }

        [Fact]
        public void SubmitClientRequest_GatesRejectBeforeAnyStorage()
        {
            PortalHostSkeleton host = CreateHost();
            PortalPrincipal noSubmit = Client(ClientGrant(permissions:
                PortalPermission.ReadOwnClientFile));
            PortalPrincipal expired = Client() with
            {
                SessionExpiresAtUtc = Now.AddMinutes(-1)
            };

            Assert.Equal(PortalErrorCode.NotFound,
                host.SubmitClientRequest(Client(), ClientRequest(
                    key: "req-gate-0001", clientId: "C-2")).ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.SubmitClientRequest(noSubmit, ClientRequest(
                    key: "req-gate-0002")).ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.SubmitClientRequest(
                    Office(PortalOfficeRole.Admin), ClientRequest(
                        key: "req-gate-0003")).ErrorCode);
            Assert.Equal(PortalErrorCode.Unauthorized,
                host.SubmitClientRequest(expired, ClientRequest(
                    key: "req-gate-0004")).ErrorCode);
            Assert.Equal(PortalErrorCode.Unauthorized,
                host.SubmitClientRequest(null, ClientRequest(
                    key: "req-gate-0005")).ErrorCode);
            Assert.Equal(PortalErrorCode.UnsupportedVersion,
                host.SubmitClientRequest(Client(), ClientRequest(
                    key: "req-gate-0006") with
                    { ApiVersion = "99" }).ErrorCode);
            PortalResult<PortalClientRequestDto> invalid =
                host.SubmitClientRequest(Client(), ClientRequest(
                    key: "req-gate-0007", subject: " "));
            Assert.Equal(PortalErrorCode.Validation, invalid.ErrorCode);
            Assert.Contains("موضوع", invalid.ErrorMessageArabic);
            Assert.Equal(PortalErrorCode.Validation,
                host.SubmitClientRequest(Client(), null).ErrorCode);

            Assert.Equal(0, host.Store.ClientRequestCount);
            Assert.Equal(0, host.IdempotencyRecordCount);
        }

        [Fact]
        public void Replay_IsNotServedAfterGrantRevokedOrDowngraded()
        {
            PortalHostSkeleton host = CreateHost();
            Assert.True(host.SubmitClientRequest(
                Client(), ClientRequest()).Success);

            PortalPrincipal revoked = Client(ClientGrant(
                revoked: Now.AddMinutes(-1)));
            PortalPrincipal downgraded = Client(ClientGrant(
                permissions: PortalPermission.ReadOwnClientFile));

            Assert.Equal(PortalErrorCode.Forbidden,
                host.SubmitClientRequest(
                    revoked, ClientRequest()).ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.SubmitClientRequest(
                    downgraded, ClientRequest()).ErrorCode);
            Assert.Equal(1, host.Store.ClientRequestCount);
        }

        [Fact]
        public void Idempotency_IsIsolatedByPrincipalAndOperation()
        {
            PortalHostSkeleton host = CreateHost();
            const string key = "shared-key-0001";

            PortalResult<PortalClientRequestDto> first =
                host.SubmitClientRequest(
                    Client(), ClientRequest(key: key));
            PortalResult<PortalClientRequestDto> otherClient =
                host.SubmitClientRequest(Client2(), ClientRequest(
                    key: key, clientId: "C-2"));
            PortalResult<PortalPaymentNotificationDto> otherOperation =
                host.NotifyClientPayment(
                    Client(), Payment(key: key));

            Assert.True(first.Success);
            Assert.True(otherClient.Success);
            Assert.NotEqual(first.Value!.RequestId,
                otherClient.Value!.RequestId);
            Assert.True(otherOperation.Success);
            Assert.Equal(2, host.Store.ClientRequestCount);
            Assert.Equal(1, host.Store.PaymentNotificationCount);
        }

        [Fact]
        public void IdempotencyRecord_CarriesReferenceFingerprintExpiry()
        {
            PortalHostSkeleton host = CreateHost();
            PortalResult<PortalClientRequestDto> result =
                host.SubmitClientRequest(Client(), ClientRequest());

            PortalIdempotencyRecord? record =
                host.GetIdempotencyRecord(new PortalIdempotencyScope
                {
                    TenantKey = "office-1",
                    PrincipalId = "client-user-1",
                    Operation = "SubmitClientRequest",
                    Key = "req-20261227-0001"
                });

            Assert.NotNull(record);
            Assert.Equal(PortalIdempotencyState.Completed,
                record!.State);
            Assert.Equal(result.Value!.RequestId,
                record.ResultReference);
            Assert.True(PortalIdempotency.IsValidFingerprint(
                record.Fingerprint));
            Assert.Equal(record.CreatedAtUtc.AddHours(24),
                record.ExpiresAtUtc);
        }

        [Fact]
        public void Idempotency_ExpiredRetentionExecutesAgain()
        {
            var clock = new MutableClock();
            PortalHostSkeleton host = CreateHost(clock);
            PortalResult<PortalClientRequestDto> first =
                host.SubmitClientRequest(Client(), ClientRequest());

            clock.Current = Now.AddHours(25);
            PortalPrincipal freshSession = ClientAt(clock.Current);
            SubmitClientRequestCommand retry = ClientRequest(
                correlation: "corr-after-retention") with
                { RequestedAtUtc = clock.Current };
            PortalResult<PortalClientRequestDto> second =
                host.SubmitClientRequest(freshSession, retry);

            Assert.True(second.Success);
            Assert.False(second.IsIdempotentReplay);
            Assert.NotEqual(first.Value!.RequestId,
                second.Value!.RequestId);
            Assert.Equal(2, host.Store.ClientRequestCount);
        }

        [Fact]
        public void ConcurrentSameKey_CreatesExactlyOneRequest()
        {
            PortalHostSkeleton host = CreateHost();
            var results =
                new PortalResult<PortalClientRequestDto>[16];

            Parallel.For(0, results.Length, i =>
                results[i] = host.SubmitClientRequest(
                    Client(), ClientRequest()));

            Assert.Equal(1, host.Store.ClientRequestCount);
            string? createdId = null;
            int successes = 0;
            foreach (PortalResult<PortalClientRequestDto> result
                in results)
            {
                if (result.Success)
                {
                    successes++;
                    createdId ??= result.Value!.RequestId;
                    Assert.Equal(createdId, result.Value!.RequestId);
                }
                else
                {
                    Assert.Equal(PortalErrorCode.InProgress,
                        result.ErrorCode);
                }
            }
            Assert.True(successes >= 1);
        }

        // ---------- إشعار الدفع ----------

        [Fact]
        public void NotifyPayment_StaysPendingAndBalanceUnchanged()
        {
            PortalHostSkeleton host = CreateHost();

            PortalResult<PortalPaymentNotificationDto> first =
                host.NotifyClientPayment(
                    Client(), Payment(amount: 1500.00m));
            PortalResult<PortalPaymentNotificationDto> replay =
                host.NotifyClientPayment(Client(), Payment(
                    amount: 1500m, correlation: "corr-pay-retry"));

            Assert.True(first.Success);
            Assert.Equal(
                PortalPaymentNotificationStatus.PendingVerification,
                first.Value!.Status);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(first.Value.NotificationId,
                replay.Value!.NotificationId);
            Assert.Equal(1, host.Store.PaymentNotificationCount);
            Assert.Equal(5000m, host.GetClientHome(
                Client(), "C-1").Value!.SignedBalance);
            Assert.Equal(1, host.GetPaymentNotifications(
                Office(PortalOfficeRole.Viewer), "C-1")
                .Value!.TotalCount);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetPaymentNotifications(Client(), "C-2")
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.NotifyClientPayment(
                    Office(PortalOfficeRole.Admin), Payment(
                        key: "pay-office-0001")).ErrorCode);
        }

        // ---------- قراءة العميل ----------

        [Fact]
        public void ClientReads_OwnScopeOnlyWithPagingAndDocuments()
        {
            PortalHostSkeleton host = CreateHost();
            PortalPrincipal client = Client();

            Assert.True(host.GetClientHome(client, "C-1").Success);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetClientHome(client, "C-2").ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetClientHome(
                    Office(PortalOfficeRole.Viewer, "office-2"),
                    "C-1").ErrorCode);
            Assert.Equal(0, host.GetClientStatement(
                Office(PortalOfficeRole.Viewer, "office-2"), "C-1")
                .Value!.TotalCount);

            PortalPageResult<PortalStatementLineDto> page =
                host.GetClientStatement(client, "C-1",
                    new PortalPageRequest(2, 2)).Value!;
            Assert.Equal(3, page.TotalCount);
            Assert.Single(page.Items);
            Assert.Equal("L-3", page.Items[0].LineId);
            Assert.Equal(PortalPageRequest.MaxPageSize,
                host.GetClientStatement(client, "C-1",
                    new PortalPageRequest(1, 5000)).Value!.PageSize);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetClientStatement(client, "C-2").ErrorCode);
            Assert.Equal(5000m, host.GetClientDues(client, "C-1")
                .Value!.Items[0].RemainingAmount);

            Assert.Equal(2, host.GetClientDocuments(client, "C-1")
                .Value!.TotalCount);
            Assert.True(host.RequestDocumentDownload(
                client, "doc-1").Success);
            Assert.Equal(PortalErrorCode.NotFound,
                host.RequestDocumentDownload(client, "doc-2")
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                host.RequestDocumentDownload(client, "doc-expired")
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                host.RequestDocumentDownload(client, "doc-missing")
                    .ErrorCode);
        }

        [Fact]
        public void ClientReads_MissingPermissionInsideScopeForbidden()
        {
            PortalHostSkeleton host = CreateHost();
            PortalPrincipal limited = Client(ClientGrant(permissions:
                PortalPermission.ReadOwnClientFile));

            Assert.True(host.GetClientHome(limited, "C-1").Success);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.GetClientStatement(limited, "C-1").ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.RequestDocumentDownload(limited, "doc-1")
                    .ErrorCode);
        }

        // ---------- قراءة اتحاد الملاك ----------

        [Fact]
        public void MemberReads_OwnUnionAndUnitOnly()
        {
            PortalHostSkeleton host = CreateHost();
            PortalPrincipal member = Member();

            Assert.True(host.GetUnionHome(
                member, "U-1", "unit-1").Success);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetUnionHome(member, "U-1", "unit-2").ErrorCode);
            Assert.Equal(1, host.GetAnnouncements(member, "U-1")
                .Value!.TotalCount);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetAnnouncements(member, "U-2").ErrorCode);
            Assert.Equal(1, host.GetMeetings(member, "U-1")
                .Value!.TotalCount);
            Assert.Equal(1200m, host.GetUnitClaims(
                member, "U-1", "unit-1").Value!.Items[0]
                .RemainingAmount);
            Assert.Equal(1, host.GetUnitReceipts(
                member, "U-1", "unit-1").Value!.TotalCount);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetUnitClaims(member, "U-1", "unit-2")
                    .ErrorCode);
        }

        [Fact]
        public void Resolutions_VoteStateVisibleOnlyToOwnUnitBoardOffice()
        {
            PortalHostSkeleton host = CreateHost();

            Assert.True(host.GetResolutions(
                Member(), "U-1", "unit-1").Success);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetResolutions(Member(), "U-1", "unit-2")
                    .ErrorCode);
            Assert.True(host.GetResolutions(
                Board(), "U-1", "unit-2").Success);
            Assert.True(host.GetResolutions(
                Office(PortalOfficeRole.Viewer), "U-1", "unit-2")
                .Success);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetResolutions(Member(), "U-2", "unit-9")
                    .ErrorCode);
        }

        // ---------- صيانة: إنشاء وقائمة وتحديث ----------

        [Fact]
        public void Maintenance_CreateReplayAndListScopes()
        {
            PortalHostSkeleton host = CreateHost();

            PortalResult<PortalMaintenanceRequestDto> first =
                host.SubmitMaintenanceRequest(Member(), Maintenance());
            PortalResult<PortalMaintenanceRequestDto> replay =
                host.SubmitMaintenanceRequest(Member(), Maintenance(
                    correlation: "corr-mnt-retry"));

            Assert.True(first.Success);
            Assert.Equal("v1", first.Value!.ConcurrencyToken);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(first.Value.MaintenanceRequestId,
                replay.Value!.MaintenanceRequestId);
            Assert.Equal(PortalErrorCode.NotFound,
                host.SubmitMaintenanceRequest(Member(), Maintenance(
                    key: "mnt-other-0001", unitId: "unit-2"))
                    .ErrorCode);

            Assert.Equal(2, host.GetMaintenanceRequests(
                Member(), "U-1", "unit-1").Value!.TotalCount);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetMaintenanceRequests(Member(), "U-1")
                    .ErrorCode);
            Assert.Equal(3, host.GetMaintenanceRequests(
                Board(), "U-1").Value!.TotalCount);
            Assert.Equal(1, host.GetMaintenanceRequests(
                Office(PortalOfficeRole.Viewer), "U-1", "unit-2")
                .Value!.TotalCount);
            Assert.Equal(PortalErrorCode.NotFound,
                host.GetMaintenanceRequest(Member(), "MNT-other")
                    .ErrorCode);
            Assert.True(host.GetMaintenanceRequest(
                Board(), "MNT-other").Success);
        }

        [Fact]
        public void MaintenanceUpdate_ManagerAndBoardOnlyWithToken()
        {
            PortalHostSkeleton host = CreateHost();

            Assert.Equal(PortalErrorCode.Forbidden,
                host.UpdateMaintenanceRequest(Member(), Update(
                    "upd-member-0001", "MNT-seed", "v2")).ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Viewer), Update(
                        "upd-viewer-0001", "MNT-seed", "v2"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Accountant), Update(
                        "upd-acct-00001", "MNT-seed", "v2"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Manager), Update(
                        "upd-missing-01", "MNT-missing", "v1"))
                    .ErrorCode);

            PortalResult<PortalMaintenanceRequestDto> boardUpdate =
                host.UpdateMaintenanceRequest(Board(), Update(
                    "upd-board-0001", "MNT-other", "v1",
                    PortalMaintenanceStatus.InProgress));
            Assert.True(boardUpdate.Success);
            Assert.Equal("v2", boardUpdate.Value!.ConcurrencyToken);

            PortalResult<PortalMaintenanceRequestDto> managerUpdate =
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Manager), Update(
                        "upd-mgr-000001", "MNT-seed", "v2"));
            Assert.True(managerUpdate.Success);
            Assert.Equal(PortalMaintenanceStatus.Done,
                managerUpdate.Value!.Status);
            Assert.Equal("v3", managerUpdate.Value.ConcurrencyToken);

            PortalResult<PortalMaintenanceRequestDto> replay =
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Manager), Update(
                        "upd-mgr-000001", "MNT-seed", "v2",
                        correlation: "corr-upd-retry"));
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal("v3", replay.Value!.ConcurrencyToken);
            Assert.Equal("v3", host.GetMaintenanceRequest(
                Office(PortalOfficeRole.Manager), "MNT-seed")
                .Value!.ConcurrencyToken);

            Assert.Equal(PortalErrorCode.DuplicateRequest,
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Manager), Update(
                        "upd-mgr-000001", "MNT-seed", "v2",
                        PortalMaintenanceStatus.Rejected)).ErrorCode);
            Assert.Equal(PortalErrorCode.Conflict,
                host.UpdateMaintenanceRequest(
                    Office(PortalOfficeRole.Manager), Update(
                        "upd-stale-0001", "MNT-seed", "v2"))
                    .ErrorCode);
        }

        // ---------- تصويت ----------

        [Fact]
        public void Vote_OwnUnitOnceReplayAndSecondKeyConflicts()
        {
            PortalHostSkeleton host = CreateHost();

            PortalResult<PortalResolutionDto> first =
                host.CastUnionVote(Member(), Vote());
            PortalResult<PortalResolutionDto> replay =
                host.CastUnionVote(Member(), Vote(
                    correlation: "corr-vote-retry"));
            PortalResult<PortalResolutionDto> secondKey =
                host.CastUnionVote(Member(), Vote(
                    key: "vote-20261227-0002"));

            Assert.True(first.Success);
            Assert.True(first.Value!.UnitHasVoted);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal(PortalErrorCode.Conflict, secondKey.ErrorCode);
            Assert.Equal(1, host.Store.VoteCount);

            PortalPageResult<PortalResolutionDto> ownView =
                host.GetResolutions(Member(), "U-1", "unit-1").Value!;
            PortalPageResult<PortalResolutionDto> neighbourView =
                host.GetResolutions(Member2(), "U-1", "unit-2")
                    .Value!;
            Assert.True(FindResolution(ownView, "R-1").UnitHasVoted);
            Assert.False(
                FindResolution(neighbourView, "R-1").UnitHasVoted);
        }

        private static PortalResolutionDto FindResolution(
            PortalPageResult<PortalResolutionDto> page, string id)
        {
            foreach (PortalResolutionDto resolution in page.Items)
            {
                if (resolution.ResolutionId == id) return resolution;
            }
            throw new InvalidOperationException(
                "قرار غير موجود في الصفحة: " + id);
        }

        [Fact]
        public void Vote_GatesTokenClosedOtherUnitAndOffice()
        {
            PortalHostSkeleton host = CreateHost();

            Assert.Equal(PortalErrorCode.NotFound,
                host.CastUnionVote(Member(), Vote(
                    key: "vote-gate-0001", unitId: "unit-2"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.Forbidden,
                host.CastUnionVote(
                    Office(PortalOfficeRole.Admin), Vote(
                        key: "vote-gate-0002")).ErrorCode);
            Assert.Equal(PortalErrorCode.Conflict,
                host.CastUnionVote(Member(), Vote(
                    key: "vote-gate-0003",
                    resolutionId: "R-closed", token: "v1"))
                    .ErrorCode);
            Assert.Equal(PortalErrorCode.NotFound,
                host.CastUnionVote(Member(), Vote(
                    key: "vote-gate-0004",
                    resolutionId: "R-missing", token: "v1"))
                    .ErrorCode);

            // رمز قديم يفشل، ثم الإرسال المصحح بالمفتاح نفسه
            // ينجح لأن الفشل لا يحجز المفتاح للأبد.
            Assert.Equal(PortalErrorCode.Conflict,
                host.CastUnionVote(Member(), Vote(
                    key: "vote-gate-0005",
                    resolutionId: "R-2", token: "v9")).ErrorCode);
            Assert.True(host.CastUnionVote(Member(), Vote(
                key: "vote-gate-0005",
                resolutionId: "R-2", token: "v1")).Success);
            Assert.Equal(1, host.Store.VoteCount);
        }

        // ---------- خط كتابة عام: فشل واستثناء وتزامن ----------

        private static PortalResult<string> DispatchCustom(
            PortalHostSkeleton host, string key,
            Func<PortalResult<string>> handler) =>
            host.DispatchWrite(
                Client(), ClientRequest(key: key), "CustomWrite",
                PortalAction.Create, PortalResourceKind.ClientRequest,
                new PortalResourceScope
                {
                    TenantKey = "office-1",
                    ClientId = "C-1"
                },
                "payload-1", handler);

        [Fact]
        public void DispatchWrite_FailureRetriesThenReplays()
        {
            PortalHostSkeleton host = CreateHost();
            int attempts = 0;
            PortalResult<string> Handler()
            {
                attempts++;
                return attempts == 1
                    ? PortalResult<string>.Fail(
                        PortalErrorCode.Conflict, "corr-custom")
                    : PortalResult<string>.Ok("done-1", "corr-custom");
            }

            Assert.Equal(PortalErrorCode.Conflict,
                DispatchCustom(host, "custom-key-001", Handler)
                    .ErrorCode);
            PortalResult<string> retried =
                DispatchCustom(host, "custom-key-001", Handler);
            PortalResult<string> replay =
                DispatchCustom(host, "custom-key-001", Handler);

            Assert.True(retried.Success);
            Assert.False(retried.IsIdempotentReplay);
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal("done-1", replay.Value);
            Assert.Equal(2, attempts);
        }

        [Fact]
        public void DispatchWrite_ExceptionIsSanitizedAndRetryable()
        {
            PortalHostSkeleton host = CreateHost();
            int attempts = 0;
            PortalResult<string> Handler()
            {
                attempts++;
                if (attempts == 1)
                    throw new InvalidOperationException(
                        "secret-internal-path");
                return PortalResult<string>.Ok(
                    "recovered", "corr-custom");
            }

            PortalResult<string> failed =
                DispatchCustom(host, "custom-key-002", Handler);
            Assert.Equal(PortalErrorCode.Internal, failed.ErrorCode);
            Assert.DoesNotContain(
                "secret-internal-path", failed.ErrorMessageArabic);
            Assert.True(DispatchCustom(
                host, "custom-key-002", Handler).Success);
        }

        [Fact]
        public void DispatchWrite_ReentrantSameKeySeesInProgress()
        {
            PortalHostSkeleton host = CreateHost();
            PortalResult<string>? inner = null;
            PortalResult<string> Handler()
            {
                inner = DispatchCustom(
                    host, "custom-key-003",
                    () => PortalResult<string>.Ok(
                        "inner", "corr-inner"));
                return PortalResult<string>.Ok(
                    "outer", "corr-outer");
            }

            PortalResult<string> outer =
                DispatchCustom(host, "custom-key-003", Handler);

            Assert.True(outer.Success);
            Assert.Equal("outer", outer.Value);
            Assert.NotNull(inner);
            Assert.Equal(PortalErrorCode.InProgress,
                inner!.ErrorCode);
            PortalResult<string> replay = DispatchCustom(
                host, "custom-key-003",
                () => PortalResult<string>.Ok("again", "corr-again"));
            Assert.True(replay.IsIdempotentReplay);
            Assert.Equal("outer", replay.Value);
        }

        // ---------- جلسة وإلغاء وحدّ معدل ----------

        [Fact]
        public void Session_RevocationVersionAndLifetimeEnforced()
        {
            PortalHostSkeleton host = CreateHost();
            host.Store.SetRevocationVersion(
                "office-1", "client-user-1", 3);

            Assert.Equal(PortalErrorCode.Unauthorized,
                host.GetClientHome(Client(), "C-1").ErrorCode);
            PortalPrincipal current = Client() with
            {
                RevocationVersion = 3
            };
            Assert.True(host.GetClientHome(current, "C-1").Success);

            PortalPrincipal tooLong = current with
            {
                SessionExpiresAtUtc = Now.AddHours(12)
            };
            Assert.Equal(PortalErrorCode.Unauthorized,
                host.GetClientHome(tooLong, "C-1").ErrorCode);
        }

        [Fact]
        public void RateLimit_WriteWindowBlocksThenRecovers()
        {
            var clock = new MutableClock();
            PortalHostSkeleton host = CreateHost(clock);
            PortalPrincipal client = Client();

            for (int i = 0; i < 30; i++)
            {
                PortalResult<PortalClientRequestDto> result =
                    host.SubmitClientRequest(client, ClientRequest(
                        key: "req-rate-" + i.ToString("D4"),
                        subject: "طلب " + i));
                Assert.True(result.Success);
            }
            PortalResult<PortalClientRequestDto> blocked =
                host.SubmitClientRequest(client, ClientRequest(
                    key: "req-rate-0030", subject: "طلب زائد"));
            Assert.Equal(PortalErrorCode.RateLimited,
                blocked.ErrorCode);
            Assert.Equal(30, host.Store.ClientRequestCount);

            clock.Current = Now.AddSeconds(61);
            PortalResult<PortalClientRequestDto> afterWindow =
                host.SubmitClientRequest(client, ClientRequest(
                    key: "req-rate-0030", subject: "طلب زائد")
                    with { RequestedAtUtc = clock.Current });
            Assert.True(afterWindow.Success);
            Assert.False(afterWindow.IsIdempotentReplay);
            Assert.Equal(31, host.Store.ClientRequestCount);
        }
    }
}
