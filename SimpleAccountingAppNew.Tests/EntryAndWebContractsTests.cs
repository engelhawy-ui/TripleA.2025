using System;
using System.Collections.Generic;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Entry;
using SimpleAccountingAppNew.Services.WebApi;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تجربة الإدخال + طبقة الويب: معاينة مبلغ التسجيل وتحويل
    /// الأرقام العربية، مسودات النماذج حفظًا واستعادة، تمرير
    /// رسوم الترخيص بأمانة، وحراس عقود الخدمات النقية.
    /// بيانات اصطناعية ومجلد مؤقت فقط — لا قاعدة حقيقية ولا واجهة.
    /// </summary>
    public class EntryAndWebContractsTests : IDisposable
    {
        private readonly string _draftDir = Path.Combine(
            Path.GetTempPath(),
            "triplea-draft-tests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_draftDir))
                Directory.Delete(_draftDir, recursive: true);
        }

        // ---------- معاينة المبلغ والأرقام العربية ----------

        [Theory]
        [InlineData("١١٢٠٠٫٥٠", 11200.50, "11,200.50")]
        [InlineData("11200.50", 11200.50, "11,200.50")]
        [InlineData("۱۱٬۲۰۰", 11200, "11,200.00")]
        [InlineData("1,234,567.89", 1234567.89, "1,234,567.89")]
        [InlineData("٥٠٠", 500, "500.00")]
        public void Preview_ReadsAnyDigits_AndGroups(
            string text, decimal expected, string grouped)
        {
            AmountPreview preview = AmountEntryPreview.Preview(text);
            Assert.Equal(AmountPreviewState.Ready, preview.State);
            Assert.Equal(expected, preview.Value);
            Assert.Equal(grouped, preview.GroupedText);
        }

        [Fact]
        public void Preview_EmptyAndUnreadable_AreDistinct()
        {
            Assert.Equal(AmountPreviewState.Empty,
                AmountEntryPreview.Preview("  ").State);
            Assert.Equal(AmountPreviewState.Unreadable,
                AmountEntryPreview.Preview("أتعاب").State);
        }

        [Fact]
        public void Preview_ArabicRendering_AndMagnitudeHint()
        {
            AmountPreview preview = AmountEntryPreview.Preview("112000");
            Assert.Equal("١١٢٬٠٠٠٫٠٠", preview.ArabicDigitsText);
            Assert.Equal("نحو 112 ألف", preview.MagnitudeHint);
            Assert.Null(AmountEntryPreview.Preview("500").MagnitudeHint);
            Assert.Equal("نحو 1.5 مليون",
                AmountEntryPreview.Preview("1500000").MagnitudeHint);
        }

        [Fact]
        public void NormalizeTypedDigits_UnifiesDigitsAndSeparators()
        {
            Assert.Equal("11200.50",
                AmountEntryPreview.NormalizeTypedDigits("١١٬٢٠٠٫٥٠"));
            Assert.Equal(string.Empty,
                AmountEntryPreview.NormalizeTypedDigits(null));
        }

        // ---------- مسودات النماذج ----------

        private FormDraftStore Store(DateTime now) =>
            new(_draftDir, utcNow: () => now);

        [Fact]
        public void Draft_SaveThenLoad_RoundTripsFields()
        {
            var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
            Store(now).Save("license-contract", "new", userKey: 7,
                new Dictionary<string, string>
                {
                    ["TotalFees"] = "١٥٠٠٠",
                    ["Notes"] = "مسودة اختبار"
                });

            FormDraftResult result =
                Store(now).TryLoad("license-contract", "new", 7);
            Assert.Equal(FormDraftLookup.Found, result.Lookup);
            Assert.Equal("١٥٠٠٠", result.Draft!.Fields["TotalFees"]);
            Assert.Equal(now, result.Draft.SavedAtUtc);
        }

        [Fact]
        public void Draft_OtherUserOrEntity_NotFound()
        {
            var now = DateTime.UtcNow;
            Store(now).Save("clients", "C-1", 7,
                new Dictionary<string, string> { ["Name"] = "س" });
            Assert.Equal(FormDraftLookup.None,
                Store(now).TryLoad("clients", "C-1", 8).Lookup);
            Assert.Equal(FormDraftLookup.None,
                Store(now).TryLoad("clients", "C-2", 7).Lookup);
        }

        [Fact]
        public void Draft_Expired_IsReportedAndDeleted()
        {
            var saved = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            Store(saved).Save("clients", "new", 7,
                new Dictionary<string, string> { ["Name"] = "س" });
            FormDraftResult result =
                Store(saved.AddDays(8)).TryLoad("clients", "new", 7);
            Assert.Equal(FormDraftLookup.Expired, result.Lookup);
            Assert.Equal(FormDraftLookup.None,
                Store(saved).TryLoad("clients", "new", 7).Lookup);
        }

        [Fact]
        public void Draft_SecretFieldOrEmpty_Rejected()
        {
            var now = DateTime.UtcNow;
            Assert.Throws<ArgumentException>(() => Store(now).Save(
                "login", "new", 7,
                new Dictionary<string, string> { ["Password"] = "x" }));
            Assert.Throws<ArgumentException>(() => Store(now).Save(
                "clients", "new", 7,
                new Dictionary<string, string> { ["Name"] = "  " }));
        }

        [Fact]
        public void Draft_Delete_RemovesIt()
        {
            var now = DateTime.UtcNow;
            Store(now).Save("clients", "new", 7,
                new Dictionary<string, string> { ["Name"] = "س" });
            Store(now).Delete("clients", "new", 7);
            Assert.Equal(FormDraftLookup.None,
                Store(now).TryLoad("clients", "new", 7).Lookup);
        }

        // ---------- تمرير رسوم الترخيص بأمانة ----------

        private static FeeTrustItem Item(
            bool estimate = false, decimal due = 10000m,
            decimal received = 0m, decimal paid = 0m, decimal refunded = 0m) =>
            new("جهاز المدينة", "رسوم ترخيص", due, estimate,
                received, paid, refunded);

        [Fact]
        public void FeeTrust_ReceiveThenPayThenRefund_Settles()
        {
            var (afterReceive, receiveLine) =
                LicenseFeePassThroughLogic.ApplyMovement(
                    Item(), FeeTrustMovementKind.ReceivedFromClient, 10000m);
            Assert.Equal(10000m, afterReceive.Held);
            Assert.False(receiveLine.IsOfficeIncome);

            var (afterPay, _) = LicenseFeePassThroughLogic.ApplyMovement(
                afterReceive, FeeTrustMovementKind.PaidToAuthority, 9500m);
            Assert.Equal(500m, afterPay.Held);
            Assert.Equal(500m, afterPay.RemainingDue);

            var (afterRefund, _) =
                LicenseFeePassThroughLogic.ApplyMovement(
                    afterPay, FeeTrustMovementKind.RefundedToClient, 500m);
            Assert.Equal(0m, afterRefund.Held);
        }

        [Fact]
        public void FeeTrust_PayMoreThanHeld_Rejected()
        {
            FeeTrustCheck check = LicenseFeePassThroughLogic.CheckMovement(
                Item(received: 4000m),
                FeeTrustMovementKind.PaidToAuthority, 5000m);
            Assert.False(check.Allowed);
            Assert.Contains("أكبر من المُمسك", check.Reason);
        }

        [Fact]
        public void FeeTrust_EstimateCannotBePaidToAuthority()
        {
            FeeTrustCheck check = LicenseFeePassThroughLogic.CheckMovement(
                Item(estimate: true, received: 10000m),
                FeeTrustMovementKind.PaidToAuthority, 10000m);
            Assert.False(check.Allowed);
            Assert.Contains("تقديري", check.Reason);
            // لكن استلامه أمانة وردّه جائزان
            Assert.True(LicenseFeePassThroughLogic.CheckMovement(
                Item(estimate: true),
                FeeTrustMovementKind.ReceivedFromClient, 10000m).Allowed);
        }

        [Fact]
        public void FeeTrust_RefundMoreThanHeld_AndNegativeHeld_Rejected()
        {
            Assert.False(LicenseFeePassThroughLogic.CheckMovement(
                Item(received: 1000m, paid: 900m),
                FeeTrustMovementKind.RefundedToClient, 200m).Allowed);
            Assert.False(LicenseFeePassThroughLogic.CheckItem(
                Item(received: 100m, paid: 200m)).Allowed);
        }

        [Fact]
        public void FeeTrust_Summary_SettledOnlyWhenNothingHeldOrDue()
        {
            var settled = LicenseFeePassThroughLogic.Summarize(new[]
            {
                Item(due: 5000m, received: 5000m, paid: 5000m)
            });
            Assert.True(settled.IsFullySettled);

            var open = LicenseFeePassThroughLogic.Summarize(new[]
            {
                Item(due: 5000m, received: 5000m, paid: 4000m)
            });
            Assert.False(open.IsFullySettled);
            Assert.Equal(1000m, open.TotalHeld);
            Assert.Equal(1000m, open.TotalRemainingDue);
        }

        // ---------- عقود طبقة الويب ----------

        private static OfficeActorContext Actor(UserRole role) =>
            new(7, "tester", role, "triple-a", "corr-1");

        [Fact]
        public void Guard_ViewerCannotCreate_AccountantCan()
        {
            var command = new RecordClientTransactionCommand(
                "idem-key-123", ClientId: 3, IsIncome: true,
                Amount: 1000m, Date: new DateTime(2026, 12, 26),
                Item: "دفعة أتعاب", Notes: null, PaymentCode: null);
            Assert.Equal(OfficeServiceErrorCode.Forbidden,
                OfficeServiceGuard.CheckRecordClientTransaction(
                    Actor(UserRole.Viewer), command)!.ErrorCode);
            Assert.Null(OfficeServiceGuard.CheckRecordClientTransaction(
                Actor(UserRole.Accountant), command));
        }

        [Fact]
        public void Guard_CommandNeedsIdempotencyKeyAndPositiveAmount()
        {
            var noKey = new RecordClientTransactionCommand(
                "", 3, true, 1000m, DateTime.Today, "دفعة", null, null);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeServiceGuard.CheckRecordClientTransaction(
                    Actor(UserRole.Admin), noKey)!.ErrorCode);

            var negative = new RecordClientTransactionCommand(
                "idem-key-123", 3, true, -5m, DateTime.Today,
                "دفعة", null, null);
            Assert.Equal(OfficeServiceErrorCode.Validation,
                OfficeServiceGuard.CheckRecordClientTransaction(
                    Actor(UserRole.Admin), negative)!.ErrorCode);
        }

        [Fact]
        public void Guard_InvalidActor_IsUnauthorized()
        {
            var bad = new OfficeActorContext(
                0, "", UserRole.Admin, "", "");
            Assert.Equal(OfficeServiceErrorCode.Unauthorized,
                OfficeServiceGuard.CheckPermission<object>(
                    bad, AppPermission.View)!.ErrorCode);
        }

        [Fact]
        public void PageRequest_NormalizesAndCaps()
        {
            PageRequest page = new PageRequest(0, 9999).Normalized();
            Assert.Equal(1, page.Page);
            Assert.Equal(PageRequest.MaxPageSize, page.PageSize);
            Assert.Equal(200, new PageRequest(3, 100).Skip);
        }

        [Fact]
        public void ActorContext_FromOfficeActor_RequiresSession()
        {
            Assert.Null(OfficeActorContext.FromOfficeActor(
                new OfficeActor(null, null, null), "triple-a"));
            OfficeActorContext? ctx = OfficeActorContext.FromOfficeActor(
                new OfficeActor(7, "tester", UserRole.Manager),
                "triple-a");
            Assert.NotNull(ctx);
            Assert.True(ctx!.IsValid);
            Assert.False(string.IsNullOrWhiteSpace(ctx.CorrelationId));
        }
    }
}
