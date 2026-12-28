using System;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات إقفال الفترات النقية: QR مستندات، إقفال فترات،
    /// مطابقة قبل قفل، مستخلص أتعاب مقيّد. بلا قاعدة ولا واجهة.
    /// </summary>
    public class AccountingPeriodTests
    {
        // ---------- QR مستندات ----------

        private static DocumentQrInput SampleQr() => new(
            "RECEIPT", "REC-2026-001", new DateOnly(2026, 12, 26),
            12345.678m, "egp", "123-456-789", "abcdef0123");

        [Fact]
        public void Qr_RoundTrip_PreservesFieldsAndRoundsMoney()
        {
            string payload = DocumentQrPayloadLogic.Build(SampleQr());
            Assert.True(DocumentQrPayloadLogic.TryParse(
                payload, out DocumentQrParsed? p, out string error), error);
            Assert.NotNull(p);
            Assert.Equal("RECEIPT", p!.DocumentKind);
            Assert.Equal("REC-2026-001", p.DocumentNumber);
            Assert.Equal(12345.68m, p.TotalAmount);
            Assert.Equal("EGP", p.Currency);
            Assert.True(DocumentQrPayloadLogic.Verify(payload, SampleQr()));
        }

        [Fact]
        public void Qr_TamperedAmount_FailsChecksum()
        {
            string payload = DocumentQrPayloadLogic.Build(SampleQr());
            string tampered = payload.Replace("12345.68", "99999.99");
            Assert.False(DocumentQrPayloadLogic.TryParse(
                tampered, out _, out string error));
            Assert.Contains("بصمة", error);
        }

        [Fact]
        public void Qr_SeparatorInNumber_IsEscapedAndRoundTrips()
        {
            var input = SampleQr() with { DocumentNumber = "A|B=C%D" };
            string payload = DocumentQrPayloadLogic.Build(input);
            Assert.True(DocumentQrPayloadLogic.Verify(payload, input));
        }

        [Fact]
        public void Qr_NegativeAmount_AndBadCurrency_Rejected()
        {
            Assert.Throws<ArgumentException>(() =>
                DocumentQrPayloadLogic.Build(SampleQr() with { TotalAmount = -1m }));
            Assert.Throws<ArgumentException>(() =>
                DocumentQrPayloadLogic.Build(SampleQr() with { Currency = "EG" }));
            Assert.Throws<ArgumentException>(() =>
                DocumentQrPayloadLogic.Build(SampleQr() with { DocumentNumber = " " }));
        }

        [Fact]
        public void Qr_UnknownVersion_Rejected()
        {
            string payload = DocumentQrPayloadLogic.Build(SampleQr());
            Assert.False(DocumentQrPayloadLogic.TryParse(
                "TA9" + payload[3..], out _, out _));
        }

        // ---------- إقفال فترات ----------

        [Fact]
        public void PeriodKey_NavigatesYearBoundary()
        {
            var dec = new PeriodKey(2026, 12);
            Assert.Equal(new PeriodKey(2027, 1), dec.Next);
            Assert.Equal(new PeriodKey(2026, 11), dec.Previous);
            Assert.Equal(new DateOnly(2026, 12, 31), dec.LastDay);
            Assert.True(dec.Contains(new DateOnly(2026, 12, 1)));
            Assert.False(dec.Contains(new DateOnly(2027, 1, 1)));
        }

        [Fact]
        public void CanPost_ClosedNever_SoftClosedAdjustmentOnly()
        {
            Assert.True(PeriodClosingLogic.CanPost(AccountingPeriodState.Open));
            Assert.False(PeriodClosingLogic.CanPost(AccountingPeriodState.SoftClosed));
            Assert.True(PeriodClosingLogic.CanPost(
                AccountingPeriodState.SoftClosed, isApprovedAdjustment: true));
            Assert.False(PeriodClosingLogic.CanPost(
                AccountingPeriodState.Closed, isApprovedAdjustment: true));
        }

        [Fact]
        public void EvaluateClose_HappyPath_Allowed()
        {
            PeriodDecision d = PeriodClosingLogic.EvaluateClose(
                new PeriodKey(2026, 12), AccountingPeriodState.SoftClosed,
                AccountingPeriodState.Closed, reconciliationCanClose: true);
            Assert.True(d.Allowed);
            Assert.Empty(d.Reasons);
        }

        [Fact]
        public void EvaluateClose_BlocksOpenPeriod_UnclosedPrevious_AndFailedRecon()
        {
            PeriodDecision d = PeriodClosingLogic.EvaluateClose(
                new PeriodKey(2026, 12), AccountingPeriodState.Open,
                AccountingPeriodState.Open, reconciliationCanClose: false,
                reconciliationBlockers: 3);
            Assert.False(d.Allowed);
            Assert.Equal(3, d.Reasons.Count);
        }

        [Fact]
        public void EvaluateClose_FirstPeriod_HasNoPreviousRequirement()
        {
            PeriodDecision d = PeriodClosingLogic.EvaluateClose(
                new PeriodKey(2026, 1), AccountingPeriodState.SoftClosed,
                previousState: null, reconciliationCanClose: true);
            Assert.True(d.Allowed);
        }

        [Fact]
        public void EvaluateReopen_RequiresReason_OtherApprover_NoLaterClosed()
        {
            var period = new PeriodKey(2026, 11);
            Assert.True(PeriodClosingLogic.EvaluateReopen(
                period, AccountingPeriodState.Closed, laterPeriodClosed: false,
                "تصحيح قيد مورد", "islam", "admin").Allowed);
            Assert.False(PeriodClosingLogic.EvaluateReopen(
                period, AccountingPeriodState.Closed, laterPeriodClosed: false,
                " ", "islam", "admin").Allowed);
            Assert.False(PeriodClosingLogic.EvaluateReopen(
                period, AccountingPeriodState.Closed, laterPeriodClosed: false,
                "سبب", "admin", "ADMIN").Allowed);
            Assert.False(PeriodClosingLogic.EvaluateReopen(
                period, AccountingPeriodState.Closed, laterPeriodClosed: true,
                "سبب", "islam", "admin").Allowed);
        }

        // ---------- مطابقة قبل قفل ----------

        private static PreCloseReconciliationInput Balanced() => new(
            TrialBalanceDebit: 100000m, TrialBalanceCredit: 100000m,
            TreasuryBookBalance: 5000m, TreasuryCountedBalance: 5000m,
            BankBookBalance: 20000m, BankStatementBalance: 20000m,
            ClientSubledgerTotal: 30000m, ClientControlTotal: 30000m,
            SupplierSubledgerTotal: 12000m, SupplierControlTotal: 12000m,
            UnpostedDraftCount: 0, UnallocatedPaymentsTotal: 0m,
            DuplicateDocumentNumberCount: 0, FutureDatedEntryCount: 0);

        [Fact]
        public void Recon_Balanced_CanClose()
        {
            PreCloseReconciliationResult r =
                PreCloseReconciliationLogic.Evaluate(Balanced());
            Assert.True(r.CanClose);
            Assert.Equal(0, r.FailedBlockerCount);
        }

        [Fact]
        public void Recon_TreasuryDifference_BlocksWithDifferenceShown()
        {
            PreCloseReconciliationResult r = PreCloseReconciliationLogic.Evaluate(
                Balanced() with { TreasuryCountedBalance = 4950m });
            Assert.False(r.CanClose);
            Assert.Equal(1, r.FailedBlockerCount);
            ReconciliationCheck treasury = Assert.Single(
                r.Checks, c => c.Code == "TREASURY");
            Assert.Equal(50.00m, treasury.Difference);
        }

        [Fact]
        public void Recon_OnePiasterTolerance_Passes()
        {
            PreCloseReconciliationResult r = PreCloseReconciliationLogic.Evaluate(
                Balanced() with { TrialBalanceCredit = 99999.99m });
            Assert.True(r.CanClose);
        }

        [Fact]
        public void Recon_WarningsDoNotBlock_ButAreCounted()
        {
            PreCloseReconciliationResult r = PreCloseReconciliationLogic.Evaluate(
                Balanced() with
                {
                    NegativeCustodyCount = 1,
                    MissingAttachmentCount = 2,
                    UnallocatedPaymentsTotal = 750m
                });
            Assert.True(r.CanClose);
            Assert.Equal(3, r.FailedWarningCount);
        }

        [Fact]
        public void Recon_NoBank_IsSkippedNotSilentlyPassed()
        {
            PreCloseReconciliationResult r = PreCloseReconciliationLogic.Evaluate(
                Balanced() with { BankBookBalance = null, BankStatementBalance = null });
            Assert.True(r.CanClose);
            ReconciliationCheck bank = Assert.Single(
                r.Checks, c => c.Code == "BANK");
            Assert.True(bank.Skipped);
            Assert.False(bank.Passed);
        }

        [Fact]
        public void Recon_DraftsAndDuplicates_Block()
        {
            PreCloseReconciliationResult r = PreCloseReconciliationLogic.Evaluate(
                Balanced() with
                {
                    UnpostedDraftCount = 2,
                    DuplicateDocumentNumberCount = 1
                });
            Assert.False(r.CanClose);
            Assert.Equal(2, r.FailedBlockerCount);
        }

        // ---------- مستخلص أتعاب مقيّد ----------

        private static RestrictedFeeExtractInput SampleExtract() => new(
            ExtractNumber: "FEE-2026-014",
            IssueDate: new DateOnly(2026, 12, 26),
            ClientCode: "C-09",
            Lines: new[]
            {
                new FeeExtractLineInput("أتعاب إشراف — هيكل خرساني", 1000000m, 4.5m),
                new FeeExtractLineInput("أتعاب ترخيص", 200000m, 2m)
            },
            PreviouslyCertifiedFees: 30000m,
            ContractFeeCap: 100000m,
            RetentionPercent: 5m,
            VatPercent: 14m,
            WithholdingPercent: 3m,
            AdvanceDeduction: 1000m);

        [Fact]
        public void FeeExtract_ComputesGrossDeductionsAndNet()
        {
            RestrictedFeeExtractResult r =
                RestrictedFeeExtractLogic.Compute(SampleExtract());
            Assert.Equal(FeeExtractStatus.Issuable, r.Status);
            Assert.Equal(49000m, r.GrossFees);            // 45000 + 4000
            Assert.Equal(79000m, r.CumulativeCertifiedFees);
            Assert.Equal(2450m, r.RetentionAmount);
            Assert.Equal(6860m, r.VatAmount);
            Assert.Equal(1470m, r.WithholdingAmount);
            Assert.Equal(50940m, r.NetDue);               // 49000+6860-2450-1470-1000
            Assert.NotNull(r.SnapshotHash);
            Assert.NotNull(r.QrPayload);
        }

        [Fact]
        public void FeeExtract_QrVerifiesAgainstNetAndSnapshotHash()
        {
            RestrictedFeeExtractInput input = SampleExtract();
            RestrictedFeeExtractResult r = RestrictedFeeExtractLogic.Compute(input);
            Assert.True(DocumentQrPayloadLogic.TryParse(
                r.QrPayload, out DocumentQrParsed? p, out _));
            Assert.Equal(RestrictedFeeExtractLogic.DocumentKind, p!.DocumentKind);
            Assert.Equal(r.NetDue, p.TotalAmount);
            Assert.Equal(r.SnapshotHash, p.ContentHash);
        }

        [Fact]
        public void FeeExtract_OverCap_BlockedWithMaxIssuable()
        {
            RestrictedFeeExtractResult r = RestrictedFeeExtractLogic.Compute(
                SampleExtract() with { ContractFeeCap = 70000m });
            Assert.Equal(FeeExtractStatus.BlockedOverCap, r.Status);
            Assert.Equal(9000m, r.ExcessOverCap);         // 79000 - 70000
            Assert.Equal(40000m, r.MaxIssuableGrossFees); // 70000 - 30000
            Assert.Null(r.QrPayload);
            Assert.Null(r.SnapshotHash);
        }

        [Fact]
        public void FeeExtract_NoCap_Issuable_AndHashStableAcrossCalls()
        {
            RestrictedFeeExtractInput input =
                SampleExtract() with { ContractFeeCap = null };
            RestrictedFeeExtractResult a = RestrictedFeeExtractLogic.Compute(input);
            RestrictedFeeExtractResult b = RestrictedFeeExtractLogic.Compute(input);
            Assert.Equal(FeeExtractStatus.Issuable, a.Status);
            Assert.Equal(a.SnapshotHash, b.SnapshotHash);
            Assert.Equal(a.QrPayload, b.QrPayload);
        }

        [Fact]
        public void FeeExtract_ChangedLine_ChangesSnapshotHash()
        {
            RestrictedFeeExtractResult a =
                RestrictedFeeExtractLogic.Compute(SampleExtract());
            RestrictedFeeExtractResult b = RestrictedFeeExtractLogic.Compute(
                SampleExtract() with { AdvanceDeduction = 1001m });
            Assert.NotEqual(a.SnapshotHash, b.SnapshotHash);
        }

        [Fact]
        public void FeeExtract_InvalidInputs_ReportedNotThrown()
        {
            RestrictedFeeExtractResult r = RestrictedFeeExtractLogic.Compute(
                SampleExtract() with
                {
                    ExtractNumber = " ",
                    Lines = Array.Empty<FeeExtractLineInput>(),
                    VatPercent = 140m
                });
            Assert.Equal(FeeExtractStatus.Invalid, r.Status);
            Assert.True(r.Errors.Count >= 3);
            Assert.Null(r.QrPayload);
        }

        [Fact]
        public void FeeExtract_LineRounding_ToPiastersPerLine()
        {
            var input = new RestrictedFeeExtractInput(
                "FEE-1", new DateOnly(2026, 12, 26), "C-01",
                new[] { new FeeExtractLineInput("بند", 333.33m, 4.5m) });
            RestrictedFeeExtractResult r = RestrictedFeeExtractLogic.Compute(input);
            Assert.Equal(15.00m, r.GrossFees); // 14.99985 -> 15.00
            Assert.Equal(15.00m, r.NetDue);
        }
    }
}
