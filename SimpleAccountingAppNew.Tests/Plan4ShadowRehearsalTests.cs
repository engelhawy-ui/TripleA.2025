using System;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — نقطة 2: تمرين إقفالات ظلية متتالية
    /// (rehearsal) على بيانات وهمية مولّدة حتميًا.
    /// التمرين ليس شهورًا حقيقية ولا يفعّل شيئًا؛
    /// اختباراته تثبت أن المسار الظلي يقفل ويطابق
    /// ويجهّز حزمة قطع، وأن بوابة الخروج ترفض عند
    /// حقن عطل مقصود بدل أن تختم دائمًا.
    /// </summary>
    public class Plan4ShadowRehearsalTests
    {
        [Fact]
        public void DefaultRehearsal_ThreeConsecutiveCloses_ZeroDifferences_ReadyForRealParallelRun()
        {
            var result = ShadowRehearsalRunner.Run();

            Assert.Equal(
                ShadowRehearsalVerdict.ReadyForRealParallelRun,
                result.Verdict);
            Assert.Equal(3, result.Months.Count);
            Assert.Equal(3, result.ConsecutiveCloses);
            Assert.All(result.Months, month =>
            {
                Assert.True(month.Close.IsClosed,
                    string.Join("؛ ", month.Close.Blockers));
                Assert.Equal(0, month.ConversionErrors);
                Assert.Equal(0, month.IngestConflicts);
                Assert.Equal(0, month.IngestRejected);
                Assert.Equal(0, month.DifferenceCount);
                Assert.Equal(0m, month.MaxAbsDifference);
                Assert.Equal(0m, month.MaxAbsPartyTieOutDifference);
                Assert.Equal(0m, month.Close.SuspenseBalance);
                Assert.Equal(0, month.Close.UnclassifiedDocuments);
                Assert.Equal(0m, month.TrialBalanceNet);
                Assert.True(month.DocumentsGenerated >= 400);
                Assert.True(month.TreasuryCash >= 0m);
                Assert.True(month.TreasuryBank >= 0m);
                Assert.True(month.TreasuryWallet >= 0m);
                // كل رقابي وخزينة حاضر في تقرير الفروق.
                Assert.Contains(month.Differences,
                    d => d.AccountCode == "1103" && d.IsControl);
                Assert.Contains(month.Differences,
                    d => d.AccountCode == "2101" && d.IsControl);
                Assert.Contains(month.Differences,
                    d => d.AccountCode == "1101" && d.IsTreasury);
                Assert.Equal(13, month.PartyTieOuts.Count);
            });
            Assert.True(result.TotalDocuments > 2_000);
            Assert.Equal(result.KindsTotal, result.KindsExercised);
            Assert.All(result.GateChecks,
                check => Assert.True(check.Passed,
                    check.Code + ": " + check.Actual));
            Assert.True(result.LatePostingRejected);
            Assert.Equal(0, result.IdempotentRerunPosted);
            Assert.True(result.IdempotentRerunSkipped > 2_000);
        }

        [Fact]
        public void Rehearsal_IsDeterministicBySeed_AndSeedChangesData()
        {
            var first = ShadowRehearsalRunner.Run();
            var again = ShadowRehearsalRunner.Run();
            var otherSeed = ShadowRehearsalRunner.Run(
                new ShadowRehearsalOptions(Seed: 42));

            Assert.Equal(first.Fingerprint, again.Fingerprint);
            Assert.Equal(
                first.Months.Select(m => m.Close.Fingerprint),
                again.Months.Select(m => m.Close.Fingerprint));
            Assert.NotEqual(first.Fingerprint, otherSeed.Fingerprint);
            Assert.True(otherSeed.IsReady);
        }

        [Fact]
        public void SixMonthsAcrossYearBoundary_CloseConsecutively()
        {
            var result = ShadowRehearsalRunner.Run(
                new ShadowRehearsalOptions(Months: 6));

            Assert.True(result.IsReady);
            Assert.Equal(6, result.ConsecutiveCloses);
            Assert.Equal(
                new[]
                {
                    "2026-10", "2026-11", "2026-12",
                    "2027-01", "2027-02", "2027-03"
                },
                result.Months.Select(m => m.Label));
        }

        [Fact]
        public void DroppedShadowDocument_GateSaysNoGo_AndNamesAccounts()
        {
            var result = ShadowRehearsalRunner.Run(
                new ShadowRehearsalOptions(
                    Fault: ShadowRehearsalFault
                        .DropShadowDocumentInLastMonth));

            Assert.Equal(ShadowRehearsalVerdict.NotReady,
                result.Verdict);
            Assert.Equal(2, result.ConsecutiveCloses);
            var last = result.Months[^1];
            Assert.False(last.Close.IsClosed);
            Assert.Contains(last.Differences,
                d => d.AccountCode == "1103" && !d.IsMatch);
            Assert.Contains(result.GateChecks,
                c => c.Code == "MAX-DIFFERENCE" && !c.Passed);
            Assert.Contains(result.GateChecks,
                c => c.Code == "PARTY-TIEOUT" && !c.Passed);
            Assert.NotNull(result.FaultInjectedAr);
        }

        [Fact]
        public void OperationalSnapshotDrift_GateSaysNoGo()
        {
            var result = ShadowRehearsalRunner.Run(
                new ShadowRehearsalOptions(
                    Fault: ShadowRehearsalFault
                        .OperationalSnapshotDriftInLastMonth));

            Assert.Equal(ShadowRehearsalVerdict.NotReady,
                result.Verdict);
            var drift = Assert.Single(result.Months[^1].Differences,
                d => !d.IsMatch);
            Assert.Equal("1101", drift.AccountCode);
            Assert.Equal(-1_250m, drift.Difference);
        }

        [Fact]
        public void StricterCriteria_ThanRehearsal_GateSaysNoGo()
        {
            var result = ShadowRehearsalRunner.Run(
                criteria: new ShadowRehearsalCriteria(
                    MinConsecutiveCloses: 4));

            Assert.Equal(ShadowRehearsalVerdict.NotReady,
                result.Verdict);
            Assert.Contains(result.GateChecks,
                c => c.Code == "CONSECUTIVE-CLOSES" && !c.Passed);
            // الإقفالات نفسها سليمة؛ المعيار وحده هو الرافض.
            Assert.Equal(3, result.ConsecutiveCloses);
        }

        [Fact]
        public void CutoverPack_BalancedUnsigned_AndSignedBuildRefusesUnsignedGates()
        {
            var result = ShadowRehearsalRunner.Run();
            var pack = Assert.IsType<ShadowRehearsalCutoverPack>(
                result.CutoverPack);

            Assert.True(pack.IsBalanced);
            Assert.False(pack.IsSigned);
            Assert.Equal(0m, pack.SuspenseAfter);
            Assert.Equal(pack.TotalDebit, pack.TotalCredit);
            Assert.True(pack.OpeningBalances.Count > 100);
            Assert.DoesNotContain(pack.OpeningBalances,
                b => b.AccountCode == OpeningCutover.SuspenseAccount);
            // قوائم الدخل لا تُفتتح: نتيجتها في أرباح مرحّلة.
            var chart = GlChartOfAccounts.DefaultProposedChart();
            Assert.All(pack.OpeningBalances, balance =>
            {
                var account = chart.Find(balance.AccountCode);
                Assert.NotNull(account);
                Assert.True(account!.Type is not (
                    GlAccountType.Revenue or GlAccountType.Expense));
            });
            Assert.Contains(pack.OpeningBalances,
                b => b.AccountCode
                    == OpeningCutover.RetainedEarningsAccount);
            Assert.NotEmpty(pack.Checklist);
            Assert.NotEmpty(pack.RealCutoverBlockers);

            // بوابات غير موقّعة تُرفض بأسبابها — لا طريق
            // مختصر من تمرين إلى قطع رسمي.
            var unsigned = ShadowRehearsalCutoverPackBuilder
                .BuildSignedCutover(chart, pack,
                    new OpeningCutoverGates(
                        TreasuryOverlapResolved: false,
                        RealFractionsReportClean: false,
                        BalancesDocumented: false,
                        SignedBy: null,
                        SanadReviewed: false));
            Assert.False(unsigned.Success);
            Assert.NotEmpty(unsigned.Errors);

            // وببوابات مكتملة (وهمية هنا للاختبار فقط)
            // يبني قيد القطع ووسيطه صفر.
            var signed = ShadowRehearsalCutoverPackBuilder
                .BuildSignedCutover(chart, pack,
                    new OpeningCutoverGates(
                        TreasuryOverlapResolved: true,
                        RealFractionsReportClean: true,
                        BalancesDocumented: true,
                        SignedBy: "REHEARSAL-TEST-APPROVER",
                        SanadReviewed: true,
                        PreparedBy: "REHEARSAL-TEST-PREPARER"));
            Assert.True(signed.Success,
                string.Join("؛ ", signed.Errors));
            Assert.Equal(0m, signed.SuspenseAfter);
            Assert.Equal(signed.TotalDebit, signed.TotalCredit);
        }

        [Fact]
        public void InvalidOptions_NoRehearsal()
        {
            var result = ShadowRehearsalRunner.Run(
                new ShadowRehearsalOptions(Months: 0));

            Assert.Equal(ShadowRehearsalVerdict.InvalidOptions,
                result.Verdict);
            Assert.NotEmpty(result.OptionErrors);
            Assert.Empty(result.Months);
            Assert.Null(result.CutoverPack);
        }

        [Fact]
        public void Report_IsLabelledRehearsal_AndCarriesRealGateNumbers()
        {
            var result = ShadowRehearsalRunner.Run();
            string report =
                ShadowRehearsalReport.BuildArabicReport(result);

            Assert.Contains("REHEARSAL", report);
            Assert.Contains("ليس شهورًا حقيقية", report);
            Assert.Contains("بوابة الخروج الكمية", report);
            Assert.Contains("غير موقّعة", report);
            Assert.Contains(result.Fingerprint, report);
            Assert.Contains(
                result.Months[0].Close.Fingerprint, report);
        }
    }
}
