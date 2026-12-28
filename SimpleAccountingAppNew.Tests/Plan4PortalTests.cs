// Plan4PortalTests.cs
// [خطة 4 — موجة 3] اختبارات عقود بوابة العميل واتحاد الملاك
// وواجهة متعددة المستخدمين: صلاحيات ونطاقات وعدم تكرار
// وتحقق أوامر، ببيانات اصطناعية فقط وبلا خادم ولا قاعدة.
using System;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4PortalTests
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

        private static PortalGrant ClientGrant(
            string clientId = "C-1",
            PortalPermission permissions = ClientFull,
            DateTime? expires = null, DateTime? revoked = null,
            string tenant = "office-1", string principal = "client-user-1") =>
            new()
            {
                GrantId = "g-" + clientId,
                TenantKey = tenant,
                PrincipalId = principal,
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = clientId,
                Permissions = permissions,
                IssuedAtUtc = Now.AddDays(-1),
                ExpiresAtUtc = expires,
                RevokedAtUtc = revoked
            };

        private static PortalGrant MemberGrant(
            string unionId = "U-1", string unitId = "unit-1",
            PortalPermission permissions = MemberFull,
            string principal = "member-1") =>
            new()
            {
                GrantId = "g-" + unionId + "-" + unitId,
                TenantKey = "office-1",
                PrincipalId = principal,
                PrincipalKind = PortalPrincipalKind.UnionMember,
                UnionId = unionId,
                UnitId = unitId,
                Permissions = permissions,
                IssuedAtUtc = Now.AddDays(-1)
            };

        private static PortalPrincipal Client(
            params PortalGrant[] grants) => new()
            {
                PrincipalId = "client-user-1",
                TenantKey = "office-1",
                Kind = PortalPrincipalKind.Client,
                DisplayName = "عميل اختبار",
                SessionId = "s-1",
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4),
                Grants = grants
            };

        private static PortalPrincipal Member(
            params PortalGrant[] grants) => new()
            {
                PrincipalId = "member-1",
                TenantKey = "office-1",
                Kind = PortalPrincipalKind.UnionMember,
                DisplayName = "عضو اختبار",
                SessionId = "s-2",
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4),
                Grants = grants
            };

        private static PortalPrincipal Office(
            PortalOfficeRole role, string tenant = "office-1") => new()
            {
                PrincipalId = "office-user-1",
                TenantKey = tenant,
                Kind = PortalPrincipalKind.OfficeUser,
                OfficeRole = role,
                DisplayName = "موظف اختبار",
                SessionId = "s-3",
                AuthenticatedAtUtc = Now.AddHours(-1),
                SessionExpiresAtUtc = Now.AddHours(4)
            };

        private static PortalResourceScope ClientScope(
            string clientId = "C-1", string tenant = "office-1") => new()
            {
                TenantKey = tenant,
                ClientId = clientId
            };

        private static PortalResourceScope UnionScope(
            string unionId = "U-1", string? unitId = "unit-1",
            string tenant = "office-1") => new()
            {
                TenantKey = tenant,
                UnionId = unionId,
                UnitId = unitId
            };

        // ---------- نطاق العميل ----------

        [Fact]
        public void Client_ReadsOwnFileStatementAndDocuments()
        {
            PortalPrincipal client = Client(ClientGrant());

            Assert.True(PortalAuthorization.Evaluate(client,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(client,
                PortalAction.Read, PortalResourceKind.ClientStatement,
                ClientScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(client,
                PortalAction.Download, PortalResourceKind.ClientDocument,
                ClientScope(), Now).Allowed);
        }

        [Fact]
        public void Client_OtherClientFileIsNotFoundNotForbidden()
        {
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                Client(ClientGrant()), PortalAction.Read,
                PortalResourceKind.ClientFile, ClientScope("C-2"), Now);

            Assert.False(decision.Allowed);
            Assert.Equal(PortalErrorCode.NotFound, decision.ErrorCode);
        }

        [Fact]
        public void Client_MissingPermissionInsideOwnScopeIsForbidden()
        {
            PortalPrincipal client = Client(ClientGrant(permissions:
                PortalPermission.ReadOwnClientFile));

            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                client, PortalAction.Read,
                PortalResourceKind.ClientStatement, ClientScope(), Now);

            Assert.False(decision.Allowed);
            Assert.Equal(PortalErrorCode.Forbidden, decision.ErrorCode);
        }

        [Fact]
        public void Client_ExpiredOrRevokedGrantGrantsNothing()
        {
            PortalPrincipal expired = Client(ClientGrant(
                expires: Now.AddMinutes(-1)));
            PortalPrincipal revoked = Client(ClientGrant(
                revoked: Now.AddMinutes(-1)));

            Assert.False(PortalAuthorization.Evaluate(expired,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope(), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(revoked,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope(), Now).Allowed);
        }

        [Fact]
        public void Client_GrantForAnotherPrincipalOrTenantIsIgnored()
        {
            PortalPrincipal client = Client(
                ClientGrant(principal: "someone-else"),
                ClientGrant(tenant: "office-2"));

            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                client, PortalAction.Read,
                PortalResourceKind.ClientFile, ClientScope(), Now);

            Assert.Equal(PortalErrorCode.NotFound, decision.ErrorCode);
        }

        [Fact]
        public void Client_CrossTenantScopeIsNotFound()
        {
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                Client(ClientGrant()), PortalAction.Read,
                PortalResourceKind.ClientFile,
                ClientScope(tenant: "office-2"), Now);

            Assert.Equal(PortalErrorCode.NotFound, decision.ErrorCode);
        }

        [Fact]
        public void Client_TwoGrantsReachTwoFilesOnly()
        {
            PortalPrincipal client = Client(
                ClientGrant("C-1"), ClientGrant("C-2"));

            Assert.True(PortalAuthorization.Evaluate(client,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope("C-2"), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(client,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope("C-3"), Now).Allowed);
        }

        [Fact]
        public void ExpiredSessionIsUnauthorized()
        {
            PortalPrincipal client = Client(ClientGrant()) with
            {
                SessionExpiresAtUtc = Now.AddMinutes(-1)
            };

            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                client, PortalAction.Read,
                PortalResourceKind.ClientFile, ClientScope(), Now);

            Assert.Equal(PortalErrorCode.Unauthorized, decision.ErrorCode);
        }

        // ---------- نطاق اتحاد الملاك ----------

        [Fact]
        public void Member_ReadsOwnUnitAnnouncementsAndMeetings()
        {
            PortalPrincipal member = Member(MemberGrant());

            Assert.True(PortalAuthorization.Evaluate(member,
                PortalAction.Read, PortalResourceKind.UnionUnit,
                UnionScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(member,
                PortalAction.Read, PortalResourceKind.UnionAnnouncement,
                UnionScope(unitId: null), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(member,
                PortalAction.Read, PortalResourceKind.UnionMeeting,
                UnionScope(unitId: null), Now).Allowed);
        }

        [Fact]
        public void Member_OtherUnitIsNotFound()
        {
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                Member(MemberGrant()), PortalAction.Read,
                PortalResourceKind.UnionUnit,
                UnionScope(unitId: "unit-2"), Now);

            Assert.Equal(PortalErrorCode.NotFound, decision.ErrorCode);
        }

        [Fact]
        public void Member_OtherUnionAnnouncementIsNotFound()
        {
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                Member(MemberGrant()), PortalAction.Read,
                PortalResourceKind.UnionAnnouncement,
                UnionScope(unionId: "U-2", unitId: null), Now);

            Assert.Equal(PortalErrorCode.NotFound, decision.ErrorCode);
        }

        [Fact]
        public void Member_VotesOnlyForOwnUnit()
        {
            PortalPrincipal member = Member(MemberGrant());

            Assert.True(PortalAuthorization.Evaluate(member,
                PortalAction.Vote, PortalResourceKind.UnionResolution,
                UnionScope(), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(member,
                PortalAction.Vote, PortalResourceKind.UnionResolution,
                UnionScope(unitId: "unit-2"), Now).Allowed);
        }

        [Fact]
        public void BoardMember_ManagesOwnUnionUnitsButNeverVotesForThem()
        {
            PortalPrincipal board = Member(MemberGrant(permissions:
                MemberFull | PortalPermission.ManageUnion));

            Assert.True(PortalAuthorization.Evaluate(board,
                PortalAction.Read, PortalResourceKind.UnionUnit,
                UnionScope(unitId: "unit-2"), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(board,
                PortalAction.Read, PortalResourceKind.MaintenanceRequest,
                UnionScope(unitId: "unit-2"), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(board,
                PortalAction.Vote, PortalResourceKind.UnionResolution,
                UnionScope(unitId: "unit-2"), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(board,
                PortalAction.Read, PortalResourceKind.UnionUnit,
                UnionScope(unionId: "U-2", unitId: "unit-2"), Now).Allowed);
        }

        [Fact]
        public void ClientGrant_NeverReachesUnionAndViceVersa()
        {
            Assert.False(PortalAuthorization.Evaluate(
                Client(ClientGrant()), PortalAction.Read,
                PortalResourceKind.UnionAnnouncement,
                UnionScope(unitId: null), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(
                Member(MemberGrant()), PortalAction.Read,
                PortalResourceKind.ClientFile, ClientScope(), Now).Allowed);
        }

        // ---------- أدوار المكتب ----------

        [Fact]
        public void OfficeViewer_ReadsAnyClientInTenantOnly()
        {
            PortalPrincipal viewer = Office(PortalOfficeRole.Viewer);

            Assert.True(PortalAuthorization.Evaluate(viewer,
                PortalAction.Read, PortalResourceKind.ClientFile,
                ClientScope("C-9"), Now).Allowed);
            Assert.Equal(PortalErrorCode.NotFound,
                PortalAuthorization.Evaluate(viewer, PortalAction.Read,
                    PortalResourceKind.ClientFile,
                    ClientScope("C-9", tenant: "office-2"), Now).ErrorCode);
        }

        [Fact]
        public void OfficeAdmin_NeverImpersonatesPersonalActions()
        {
            PortalPrincipal admin = Office(PortalOfficeRole.Admin);

            Assert.False(PortalAuthorization.Evaluate(admin,
                PortalAction.Create, PortalResourceKind.PaymentNotification,
                ClientScope(), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(admin,
                PortalAction.Vote, PortalResourceKind.UnionResolution,
                UnionScope(), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(admin,
                PortalAction.Create, PortalResourceKind.ClientRequest,
                ClientScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(admin,
                PortalAction.Read, PortalResourceKind.PaymentNotification,
                ClientScope(), Now).Allowed);
        }

        [Fact]
        public void OfficeRoles_PortalAccessManagedByManagerAndAdminOnly()
        {
            Assert.False(PortalAuthorization.Evaluate(
                Office(PortalOfficeRole.Viewer), PortalAction.Manage,
                PortalResourceKind.PortalAccess, ClientScope(), Now).Allowed);
            Assert.False(PortalAuthorization.Evaluate(
                Office(PortalOfficeRole.Accountant), PortalAction.Manage,
                PortalResourceKind.PortalAccess, ClientScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(
                Office(PortalOfficeRole.Manager), PortalAction.Manage,
                PortalResourceKind.PortalAccess, ClientScope(), Now).Allowed);
            Assert.True(PortalAuthorization.Evaluate(
                Office(PortalOfficeRole.Admin), PortalAction.Manage,
                PortalResourceKind.PortalAccess, ClientScope(), Now).Allowed);
        }

        [Fact]
        public void OfficeRolePermissions_ExcludePersonalPermissions()
        {
            foreach (PortalOfficeRole role in
                Enum.GetValues<PortalOfficeRole>())
            {
                PortalPermission permissions =
                    PortalAuthorization.PermissionsOf(role);
                Assert.Equal(0, (int)(permissions
                    & PortalPermission.CastVote));
                Assert.Equal(0, (int)(permissions
                    & PortalPermission.NotifyPayment));
            }
            Assert.Equal(PortalPermission.None,
                PortalAuthorization.PermissionsOf(PortalOfficeRole.None));
        }

        [Fact]
        public void UndefinedActionOnResourceIsForbidden()
        {
            PortalAccessDecision decision = PortalAuthorization.Evaluate(
                Member(MemberGrant()), PortalAction.Download,
                PortalResourceKind.UnionAnnouncement,
                UnionScope(unitId: null), Now);

            Assert.Equal(PortalErrorCode.Forbidden, decision.ErrorCode);
        }

        // ---------- عدم التكرار ----------

        private static PortalIdempotencyScope Scope(
            string key = "req-20261227-0001",
            string principal = "client-user-1",
            string operation = "SubmitClientRequest",
            string tenant = "office-1") => new()
            {
                TenantKey = tenant,
                PrincipalId = principal,
                Operation = operation,
                Key = key
            };

        private static PortalIdempotencyRecord Record(
            PortalIdempotencyState state, string fingerprint,
            PortalIdempotencyScope? scope = null,
            DateTime? expires = null) => new()
            {
                Scope = scope ?? Scope(),
                Fingerprint = fingerprint,
                State = state,
                ResultReference = "REQ-1",
                CreatedAtUtc = Now.AddMinutes(-5),
                CompletedAtUtc = state
                    == PortalIdempotencyState.Completed ? Now : null,
                ExpiresAtUtc = expires
                    ?? PortalIdempotency.ExpiryFrom(Now)
            };

        [Theory]
        [InlineData("short")]
        [InlineData("")]
        [InlineData("has space in key")]
        [InlineData("مفتاح-عربي-طويل")]
        public void IdempotencyKey_RejectsInvalidShapes(string key)
        {
            Assert.False(PortalIdempotency.IsValidKey(key));
        }

        [Fact]
        public void IdempotencyKey_AcceptsUuidAndBoundedKeys()
        {
            Assert.True(PortalIdempotency.IsValidKey(
                "550e8400-e29b-41d4-a716-446655440000"));
            Assert.True(PortalIdempotency.IsValidKey("req:2026.12_27-1"));
            Assert.False(PortalIdempotency.IsValidKey(
                new string('a', PortalIdempotency.MaxKeyLength + 1)));
        }

        [Fact]
        public void Fingerprint_IsStableSha256Hex()
        {
            string first = PortalIdempotency.ComputeFingerprint("a|1|EGP");
            string second = PortalIdempotency.ComputeFingerprint("a|1|EGP");
            string other = PortalIdempotency.ComputeFingerprint("a|2|EGP");

            Assert.Equal(first, second);
            Assert.NotEqual(first, other);
            Assert.True(PortalIdempotency.IsValidFingerprint(first));
            Assert.False(PortalIdempotency.IsValidFingerprint("xyz"));
        }

        [Fact]
        public void Idempotency_NoRecordExecutes()
        {
            string fingerprint =
                PortalIdempotency.ComputeFingerprint("payload");

            Assert.Equal(PortalIdempotencyDecision.Execute,
                PortalIdempotency.Decide(null, Scope(), fingerprint, Now));
        }

        [Fact]
        public void Idempotency_CompletedSamePayloadReplays()
        {
            string fingerprint =
                PortalIdempotency.ComputeFingerprint("payload");

            Assert.Equal(PortalIdempotencyDecision.Replay,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.Completed, fingerprint),
                    Scope(), fingerprint, Now));
        }

        [Fact]
        public void Idempotency_SameKeyDifferentPayloadConflicts()
        {
            string first = PortalIdempotency.ComputeFingerprint("one");
            string second = PortalIdempotency.ComputeFingerprint("two");

            Assert.Equal(
                PortalIdempotencyDecision.ConflictDifferentPayload,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.Completed, first),
                    Scope(), second, Now));
            Assert.Equal(
                PortalIdempotencyDecision.ConflictDifferentPayload,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.InProgress, first),
                    Scope(), second, Now));
        }

        [Fact]
        public void Idempotency_InProgressWaitsAndFailureRetries()
        {
            string fingerprint =
                PortalIdempotency.ComputeFingerprint("payload");

            Assert.Equal(PortalIdempotencyDecision.WaitInProgress,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.InProgress, fingerprint),
                    Scope(), fingerprint, Now));
            Assert.Equal(PortalIdempotencyDecision.RetryAfterFailure,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.Failed, fingerprint),
                    Scope(), fingerprint, Now));
        }

        [Fact]
        public void Idempotency_ScopeIsolatesUserOperationAndTenant()
        {
            string fingerprint =
                PortalIdempotency.ComputeFingerprint("payload");
            PortalIdempotencyRecord existing =
                Record(PortalIdempotencyState.Completed, fingerprint);

            Assert.Equal(PortalIdempotencyDecision.Execute,
                PortalIdempotency.Decide(existing,
                    Scope(principal: "client-user-2"), fingerprint, Now));
            Assert.Equal(PortalIdempotencyDecision.Execute,
                PortalIdempotency.Decide(existing,
                    Scope(operation: "NotifyClientPayment"),
                    fingerprint, Now));
            Assert.Equal(PortalIdempotencyDecision.Execute,
                PortalIdempotency.Decide(existing,
                    Scope(tenant: "office-2"), fingerprint, Now));
        }

        [Fact]
        public void Idempotency_ExpiredRecordExecutesAgain()
        {
            string fingerprint =
                PortalIdempotency.ComputeFingerprint("payload");

            Assert.Equal(PortalIdempotencyDecision.Execute,
                PortalIdempotency.Decide(
                    Record(PortalIdempotencyState.Completed, fingerprint,
                        expires: Now.AddMinutes(-1)),
                    Scope(), fingerprint, Now));
            Assert.Equal(Now.AddHours(24),
                PortalIdempotency.ExpiryFrom(Now));
        }

        [Fact]
        public void Idempotency_StorageKeyEscapesSeparators()
        {
            PortalIdempotencyScope scope = Scope(principal: "a|b");

            Assert.DoesNotContain("a|b", scope.StorageKey());
            Assert.Equal(4, scope.StorageKey().Split('|').Length);
        }

        // ---------- تحقق الأوامر ----------

        private static SubmitClientRequestCommand ClientRequest() => new()
        {
            IdempotencyKey = "req-20261227-0001",
            CorrelationId = "corr-1",
            RequestedAtUtc = Now,
            ClientId = "C-1",
            Category = PortalClientRequestCategory.DocumentRequest,
            Subject = "نسخة عقد",
            Body = "أرجو إرسال نسخة من العقد."
        };

        [Fact]
        public void Commands_ValidShapesPass()
        {
            Assert.True(ClientRequest().Validate().IsValid);
            Assert.True(new NotifyClientPaymentCommand
            {
                IdempotencyKey = "pay-20261227-0001",
                CorrelationId = "corr-2",
                RequestedAtUtc = Now,
                ClientId = "C-1",
                Amount = 1500m,
                Currency = "EGP",
                PaidOn = Now.Date,
                Method = "تحويل بنكي",
                Reference = "REF-1"
            }.Validate().IsValid);
            Assert.True(new SubmitMaintenanceRequestCommand
            {
                IdempotencyKey = "mnt-20261227-0001",
                CorrelationId = "corr-3",
                RequestedAtUtc = Now,
                UnionId = "U-1",
                UnitId = "unit-1",
                Title = "تسريب",
                Description = "تسريب في الحمام المشترك."
            }.Validate().IsValid);
            Assert.True(new CastUnionVoteCommand
            {
                IdempotencyKey = "vote-20261227-0001",
                CorrelationId = "corr-4",
                RequestedAtUtc = Now,
                UnionId = "U-1",
                UnitId = "unit-1",
                ResolutionId = "R-1",
                Choice = PortalVoteChoice.Approve,
                ConcurrencyToken = "v1.3"
            }.Validate().IsValid);
        }

        [Fact]
        public void Commands_EnvelopeIsEnforcedOnEveryWrite()
        {
            SubmitClientRequestCommand badKey = ClientRequest() with
            {
                IdempotencyKey = "x"
            };
            SubmitClientRequestCommand badVersion = ClientRequest() with
            {
                ApiVersion = "99"
            };
            SubmitClientRequestCommand noCorrelation =
                ClientRequest() with { CorrelationId = " " };

            Assert.False(badKey.Validate().IsValid);
            Assert.False(badVersion.Validate().IsValid);
            Assert.False(noCorrelation.Validate().IsValid);
        }

        [Fact]
        public void PaymentNotification_RejectsBadMoneyAndFutureDate()
        {
            var command = new NotifyClientPaymentCommand
            {
                IdempotencyKey = "pay-20261227-0002",
                CorrelationId = "corr-5",
                RequestedAtUtc = Now,
                ClientId = "C-1",
                Amount = -10m,
                Currency = "EG",
                PaidOn = Now.Date.AddDays(1),
                Method = "نقدي"
            };

            PortalValidationResult result = command.Validate();

            Assert.False(result.IsValid);
            Assert.Equal(3, result.Errors.Count);
        }

        [Fact]
        public void Vote_RequiresConcurrencyToken()
        {
            var command = new CastUnionVoteCommand
            {
                IdempotencyKey = "vote-20261227-0002",
                CorrelationId = "corr-6",
                RequestedAtUtc = Now,
                UnionId = "U-1",
                UnitId = "unit-1",
                ResolutionId = "R-1",
                Choice = PortalVoteChoice.Reject,
                ConcurrencyToken = ""
            };

            Assert.False(command.Validate().IsValid);
        }

        // ---------- مغلف وترقيم وجلسة وحدود ----------

        [Fact]
        public void ResultEnvelope_CarriesReplayFlagAndArabicError()
        {
            PortalResult<string> ok =
                PortalResult<string>.Ok("REQ-1", "corr-1", isReplay: true);
            PortalResult<string> fail = PortalResult<string>.Fail(
                PortalErrorCode.NotFound, "corr-2");

            Assert.True(ok.Success);
            Assert.True(ok.IsIdempotentReplay);
            Assert.False(fail.Success);
            Assert.Equal(PortalErrorCode.NotFound, fail.ErrorCode);
            Assert.False(string.IsNullOrWhiteSpace(
                fail.ErrorMessageArabic));
            Assert.Equal("corr-2", fail.CorrelationId);
        }

        [Fact]
        public void PageRequest_IsCappedAndNormalized()
        {
            PortalPageRequest page = new PortalPageRequest(0, 5000)
                .Normalized();

            Assert.Equal(1, page.Page);
            Assert.Equal(PortalPageRequest.MaxPageSize, page.PageSize);
            Assert.Equal(0, page.Skip);
            Assert.Equal(100, new PortalPageRequest(2, 100).Skip);
        }

        [Fact]
        public void SessionClaims_EnforceLifetimeAndRevocation()
        {
            var claims = new PortalSessionClaims
            {
                PrincipalId = "client-user-1",
                TenantKey = "office-1",
                Kind = PortalPrincipalKind.Client,
                SessionId = "s-1",
                IssuedAtUtc = Now.AddHours(-1),
                ExpiresAtUtc = Now.AddHours(4),
                RevocationVersion = 2
            };

            Assert.True(claims.IsValidAt(Now, 2));
            Assert.False(claims.IsValidAt(Now, 3));
            Assert.False((claims with
            {
                ExpiresAtUtc = claims.IssuedAtUtc.AddHours(13)
            }).IsValidAt(Now, 2));
        }

        [Fact]
        public void ApiVersionAndRateLimitsAreBounded()
        {
            Assert.True(PortalApiVersion.IsSupported(
                PortalApiVersion.Current));
            Assert.False(PortalApiVersion.IsSupported("2"));
            Assert.False(PortalApiVersion.IsSupported(null));

            PortalRateLimitPolicy write = PortalRateLimitPolicy.DefaultFor(
                PortalPrincipalKind.Client, isWrite: true);
            PortalRateLimitPolicy officeRead =
                PortalRateLimitPolicy.DefaultFor(
                    PortalPrincipalKind.OfficeUser, isWrite: false);

            Assert.True(write.IsValid);
            Assert.True(write.PermitLimit < officeRead.PermitLimit);
        }

        [Fact]
        public void Dtos_ComputeRemainingAmounts()
        {
            var due = new PortalDueItemDto
            {
                Amount = 1000m,
                PaidAmount = 250m,
                Currency = "EGP"
            };
            var claim = new PortalUnitClaimDto
            {
                Amount = 600m,
                PaidAmount = 600m,
                Currency = "EGP"
            };

            Assert.Equal(750m, due.RemainingAmount);
            Assert.Equal(0m, claim.RemainingAmount);
        }
    }
}
