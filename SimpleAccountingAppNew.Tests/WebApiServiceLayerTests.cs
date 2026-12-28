using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.WebApi;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// طبقة خدمات الويب: رمز تزامن، تنفيذ بعدم تكرار (إعادة
    /// إرسال/بصمة/نطاق/انتهاء/تزامن)، خط صلاحية قبل إعادة
    /// النتيجة، وملف فاعل بصلاحياته. بيانات اصطناعية ومخزن
    /// ذاكري فقط — لا قاعدة ولا شبكة ولا جلسة عالمية.
    /// </summary>
    public class WebApiServiceLayerTests
    {
        private static OfficeActorContext Actor(
            UserRole role, int userKey = 7, string company = "triple-a") =>
            new(userKey, "tester", role, company, "corr-1");

        private static RecordClientTransactionCommand Command(
            string key = "idem-key-123", decimal amount = 1000m) =>
            new(key, ClientId: 3, IsIncome: true, Amount: amount,
                Date: new DateTime(2026, 12, 26), Item: "دفعة أتعاب",
                Notes: null, PaymentCode: null);

        private static IdempotentCommandExecutor Executor(
            Func<DateTime>? clock = null, TimeSpan? retention = null) =>
            new(new InMemoryIdempotencyStore(clock), retention, clock);

        // ---------- رمز التزامن ----------

        [Fact]
        public void ConcurrencyToken_RoundTripsAndAdvances()
        {
            string token = OfficeConcurrencyToken.FromVersion(4);
            Assert.True(OfficeConcurrencyToken.TryParse(token, out long v));
            Assert.Equal(4, v);
            Assert.Equal(OfficeConcurrencyToken.FromVersion(5),
                OfficeConcurrencyToken.Next(token));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OfficeConcurrencyToken.FromVersion(0));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("4")]
        [InlineData("v2.4")]
        [InlineData("v1.0")]
        [InlineData("v1.-3")]
        [InlineData("v1.abc")]
        public void ConcurrencyToken_MalformedRejected(string? token) =>
            Assert.False(OfficeConcurrencyToken.TryParse(token, out _));

        [Fact]
        public void ConcurrencyCheck_OkStaleAndMissing()
        {
            Assert.Null(OfficeConcurrencyToken.Check<object>(
                OfficeConcurrencyToken.FromVersion(3), currentVersion: 3));
            Assert.Equal(OfficeServiceErrorCode.Conflict,
                OfficeConcurrencyToken.Check<object>(
                    OfficeConcurrencyToken.FromVersion(2),
                    currentVersion: 3)!.ErrorCode);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeConcurrencyToken.Check<object>(null, 3)!.ErrorCode);
        }

        // ---------- عدم التكرار ----------

        [Fact]
        public async Task Replay_SameKeySamePayload_HandlerRunsOnce()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 5000m)));
            }

            var first = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), Handler);
            var replay = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), Handler);

            Assert.True(first.Success);
            Assert.Equal(first.Value, replay.Value);
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task SameKeyDifferentPayload_RejectedNotExecuted()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 5000m)));
            }

            await executor.ExecuteAsync(Actor(UserRole.Accountant),
                "RecordClientTransaction", Command(amount: 1000m), Handler);
            var clash = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(amount: 2000m), Handler);

            Assert.False(clash.Success);
            Assert.Equal(OfficeServiceErrorCode.DuplicateRequest,
                clash.ErrorCode);
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task Scope_OtherUserCompanyOrOperation_NotReplayed()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(calls, 3, 0m)));
            }

            await executor.ExecuteAsync(Actor(UserRole.Accountant),
                "RecordClientTransaction", Command(), Handler);
            // مستخدم آخر بالمفتاح نفسه: تنفيذ مستقل، لا نتيجة غيره
            var otherUser = await executor.ExecuteAsync(
                Actor(UserRole.Accountant, userKey: 8),
                "RecordClientTransaction", Command(), Handler);
            // شركة أخرى
            await executor.ExecuteAsync(
                Actor(UserRole.Accountant, company: "other-office"),
                "RecordClientTransaction", Command(), Handler);
            // عملية أخرى
            await executor.ExecuteAsync(Actor(UserRole.Accountant),
                "OtherOperation", Command(), Handler);

            Assert.Equal(4, calls);
            Assert.Equal(2, otherUser.Value!.TransactionId);
        }

        [Fact]
        public async Task FailureNotCached_RetryWithSameKeyExecutes()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(calls == 1
                    ? OfficeServiceResult<RecordedTransactionDto>.Fail(
                        OfficeServiceErrorCode.Conflict, "تعارض مؤقت")
                    : OfficeServiceResult<RecordedTransactionDto>.Ok(
                        new(10, 3, 5000m)));
            }

            var failed = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), Handler);
            var retried = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), Handler);

            Assert.False(failed.Success);
            Assert.True(retried.Success);
            Assert.Equal(2, calls);
        }

        [Fact]
        public async Task HandlerException_BecomesInternalWithoutLeak()
        {
            IdempotentCommandExecutor executor = Executor();
            var result = await executor.ExecuteAsync<RecordedTransactionDto>(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(),
                _ => throw new InvalidOperationException(
                    "secret-db-path-detail"));

            Assert.False(result.Success);
            Assert.Equal(OfficeServiceErrorCode.Internal, result.ErrorCode);
            Assert.DoesNotContain("secret", result.ErrorMessageArabic);

            // الفشل غير محفوظ: إعادة بالمفتاح نفسه تنفّذ
            var retried = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(),
                _ => Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 1m))));
            Assert.True(retried.Success);
        }

        [Fact]
        public async Task ConcurrentDuplicates_SingleExecution()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            async Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                int mine = Interlocked.Increment(ref calls);
                await Task.Delay(50);
                return OfficeServiceResult<RecordedTransactionDto>.Ok(
                    new(mine, 3, 0m));
            }

            var tasks = Enumerable.Range(0, 8).Select(_ =>
                executor.ExecuteAsync(Actor(UserRole.Accountant),
                    "RecordClientTransaction", Command(), Handler))
                .ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.Equal(1, calls);
            Assert.All(results, r => Assert.True(r.Success));
            Assert.All(results,
                r => Assert.Equal(1, r.Value!.TransactionId));
        }

        [Fact]
        public async Task CancelledCreator_DoesNotStickInFlightEntry()
        {
            IdempotentCommandExecutor executor = Executor();
            var started = new TaskCompletionSource();
            using var cts = new CancellationTokenSource();
            async Task<OfficeServiceResult<RecordedTransactionDto>>
                Hanging(CancellationToken ct)
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return OfficeServiceResult<RecordedTransactionDto>.Ok(
                    new(1, 3, 0m));
            }

            Task<OfficeServiceResult<RecordedTransactionDto>> first =
                executor.ExecuteAsync(Actor(UserRole.Accountant),
                    "RecordClientTransaction", Command(), Hanging,
                    cts.Token);
            await started.Task;
            cts.Cancel();
            var cancelled = await first;
            Assert.False(cancelled.Success);

            // إعادة بالمفتاح نفسه تنفّذ فعلًا، لا تلتحق بقيد
            // مكتمل عالق من المحاولة الملغاة
            var retried = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(),
                _ => Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 1m))));
            Assert.True(retried.Success);
            Assert.Equal(10, retried.Value!.TransactionId);
        }

        [Fact]
        public async Task ExpiredRecord_KeyReusableAsNewIntent()
        {
            DateTime now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
            IdempotentCommandExecutor executor = Executor(
                clock: () => now, retention: TimeSpan.FromHours(1));
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(calls, 3, 0m)));
            }

            await executor.ExecuteAsync(Actor(UserRole.Accountant),
                "RecordClientTransaction", Command(), Handler);
            now = now.AddHours(2);
            var afterExpiry = await executor.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), Handler);

            Assert.Equal(2, calls);
            Assert.Equal(2, afterExpiry.Value!.TransactionId);
        }

        [Fact]
        public async Task InvalidActorOrKey_HandlerNeverRuns()
        {
            IdempotentCommandExecutor executor = Executor();
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(1, 3, 0m)));
            }

            var badActor = await executor.ExecuteAsync(
                new OfficeActorContext(0, "", UserRole.Admin, "", ""),
                "RecordClientTransaction", Command(), Handler);
            var badKey = await executor.ExecuteAsync(
                Actor(UserRole.Admin), "RecordClientTransaction",
                Command(key: "x"), Handler);

            Assert.Equal(OfficeServiceErrorCode.Unauthorized,
                badActor.ErrorCode);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                badKey.ErrorCode);
            Assert.Equal(0, calls);
        }

        // ---------- خط التنفيذ: صلاحية قبل الإعادة ----------

        [Fact]
        public async Task Pipeline_PermissionCheckedBeforeReplay()
        {
            var pipeline = new OfficeCommandPipeline(Executor());
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 5000m)));
            }

            var ok = await pipeline.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), AppPermission.Create, Handler);
            Assert.True(ok.Success);

            // نفس المستخدم بعد تخفيض دوره: لا يستلم النتيجة
            // المحفوظة ولا ينفّذ — الصلاحية أولًا
            var downgraded = await pipeline.ExecuteAsync(
                Actor(UserRole.Viewer), "RecordClientTransaction",
                Command(), AppPermission.Create, Handler);
            Assert.Equal(OfficeServiceErrorCode.Forbidden,
                downgraded.ErrorCode);
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task Pipeline_ValidationFailureNotCached()
        {
            var pipeline = new OfficeCommandPipeline(Executor());
            int calls = 0;
            Task<OfficeServiceResult<RecordedTransactionDto>> Handler(
                CancellationToken _)
            {
                calls++;
                return Task.FromResult(OfficeServiceResult<
                    RecordedTransactionDto>.Ok(new(10, 3, 0m)));
            }

            RecordClientTransactionCommand bad = Command(amount: -5m);
            var rejected = await pipeline.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                bad, AppPermission.Create, Handler,
                validate: () => OfficeServiceGuard
                    .CheckRecordClientTransaction(
                        Actor(UserRole.Accountant), bad));
            Assert.Equal(OfficeServiceErrorCode.Validation,
                rejected.ErrorCode);
            Assert.Equal(0, calls);

            var fixedRetry = await pipeline.ExecuteAsync(
                Actor(UserRole.Accountant), "RecordClientTransaction",
                Command(), AppPermission.Create, Handler);
            Assert.True(fixedRetry.Success);
            Assert.Equal(1, calls);
        }

        // ---------- أمر معدِّل برمز نسخة ----------

        private static UpdateClientContactCommand Contact(
            string token, string? phone = "01000000000",
            string? address = null) =>
            new("idem-contact-1", ClientId: 3, ConcurrencyToken: token,
                PhoneNumber: phone, Address: address);

        [Fact]
        public void UpdateContactGuard_RoleTokenAndShape()
        {
            string token = OfficeConcurrencyToken.FromVersion(2);
            Assert.Null(OfficeServiceGuard.CheckUpdateClientContact(
                Actor(UserRole.Employee), Contact(token)));
            Assert.Equal(OfficeServiceErrorCode.Forbidden,
                OfficeServiceGuard.CheckUpdateClientContact(
                    Actor(UserRole.Viewer), Contact(token))!.ErrorCode);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeServiceGuard.CheckUpdateClientContact(
                    Actor(UserRole.Admin), Contact("bogus"))!.ErrorCode);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeServiceGuard.CheckUpdateClientContact(
                    Actor(UserRole.Admin),
                    Contact(token, phone: null, address: null))!.ErrorCode);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeServiceGuard.CheckUpdateClientContact(
                    Actor(UserRole.Admin),
                    Contact(token, phone: new string('0', 21)))!.ErrorCode);
            // نص فارغ = مسح صريح مشروع
            Assert.Null(OfficeServiceGuard.CheckUpdateClientContact(
                Actor(UserRole.Admin), Contact(token, phone: "")));
        }

        // ---------- ملف الفاعل وDTOs على السلك ----------

        [Fact]
        public void ActorProfile_PermissionsMirrorMatrix()
        {
            ActorProfileDto viewer =
                ActorProfileDto.FromActor(Actor(UserRole.Viewer))!;
            Assert.Equal("Viewer", viewer.Role);
            Assert.Contains("View", viewer.Permissions);
            Assert.DoesNotContain("Create", viewer.Permissions);

            ActorProfileDto manager =
                ActorProfileDto.FromActor(Actor(UserRole.Manager))!;
            Assert.DoesNotContain("ManageUsers", manager.Permissions);
            Assert.DoesNotContain("Restore", manager.Permissions);
            Assert.Contains("ApproveCertificates", manager.Permissions);

            ActorProfileDto admin =
                ActorProfileDto.FromActor(Actor(UserRole.Admin))!;
            Assert.Equal(Enum.GetValues<AppPermission>().Length,
                admin.Permissions.Count);

            Assert.Null(ActorProfileDto.FromActor(null));
            Assert.Null(ActorProfileDto.FromActor(
                new OfficeActorContext(0, "", UserRole.Admin, "", "")));
        }

        [Fact]
        public void Dtos_SerializeForWireWithoutEntities()
        {
            var page = new PageResult<ClientSummaryDto>(
                new List<ClientSummaryDto>
                {
                    new(3, "C-3", "عميل تجريبي", 1250.50m, false,
                        OfficeConcurrencyToken.FromVersion(2))
                },
                TotalCount: 1, Page: 1, PageSize: 50);
            string json = JsonSerializer.Serialize(
                OfficeServiceResult<PageResult<ClientSummaryDto>>.Ok(page));
            var back = JsonSerializer.Deserialize<
                OfficeServiceResult<PageResult<ClientSummaryDto>>>(json);

            Assert.True(back!.Success);
            Assert.Equal(1250.50m, back.Value!.Items[0].Balance);
            Assert.Equal("v1.2", back.Value.Items[0].ConcurrencyToken);
        }
    }
}
