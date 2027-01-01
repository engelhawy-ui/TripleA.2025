using System;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Finance;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 8: التزامات قبل الفاتورة (التزام/مفوتر/
    /// مدفوع/متبقٍ)، أعمار AR/AP بشرائح، واحتجاز. منطق نقي
    /// decimal فقط ببيانات مصطنعة — لا قاعدة بيانات ولا ملفات.
    /// </summary>
    public class Plan4FinanceTests
    {
        private static readonly DateOnly AsOf = new(2026, 12, 31);

        // ---------- الالتزامات قبل الفاتورة ----------

        private static Plan4CommitmentInput Commitment(
            string id, decimal committed, decimal invoiced, decimal paid,
            Plan4FinanceDirection direction = Plan4FinanceDirection.Payable,
            string currency = "EGP") => new()
            {
                Id = id,
                PartyId = "P-1",
                PartyName = "طرف",
                Direction = direction,
                Currency = currency,
                CommittedAmount = committed,
                InvoicedAmount = invoiced,
                PaidAmount = paid
            };

        [Fact]
        public void Commitment_PartialInvoiceAndPayment()
        {
            var line = Plan4CommitmentLedger.Calculate(
                Commitment("C1", 1000m, 400m, 150m));
            Assert.Equal(600m, line.UninvoicedRemaining);
            Assert.Equal(250m, line.InvoicedOutstanding);
            Assert.Equal(0m, line.AdvanceAmount);
            Assert.Equal(850m, line.RemainingObligation);
            Assert.Equal<decimal?>(40m, line.InvoicedPercent);
            Assert.Equal<decimal?>(15m, line.PaidPercent);
            Assert.Equal(Plan4CommitmentStatus.PartiallyPaid, line.Status);
            Assert.Equal(Plan4CommitmentFlags.None, line.Flags);
        }

        [Fact]
        public void Commitment_AdvancePaymentReducesRemainingBeforeInvoice()
        {
            var line = Plan4CommitmentLedger.Calculate(
                Commitment("C2", 1000m, 0m, 300m));
            Assert.Equal(1000m, line.UninvoicedRemaining);
            Assert.Equal(300m, line.AdvanceAmount);
            Assert.Equal(700m, line.RemainingObligation);
            Assert.Equal(Plan4CommitmentStatus.AdvancePaid, line.Status);
            Assert.True(line.Flags.HasFlag(
                Plan4CommitmentFlags.PaidAheadOfInvoice));
        }

        [Fact]
        public void Commitment_FullyInvoicedUnpaid_AndOpen_AndEmpty()
        {
            var full = Plan4CommitmentLedger.Calculate(
                Commitment("C3", 500m, 500m, 0m));
            Assert.Equal(
                Plan4CommitmentStatus.FullyInvoicedUnpaid, full.Status);
            Assert.True(full.Flags.HasFlag(
                Plan4CommitmentFlags.FullyInvoiced));
            Assert.Equal(500m, full.RemainingObligation);

            var open = Plan4CommitmentLedger.Calculate(
                Commitment("C4", 500m, 0m, 0m));
            Assert.Equal(Plan4CommitmentStatus.Open, open.Status);

            var empty = Plan4CommitmentLedger.Calculate(
                Commitment("C5", 0m, 0m, 0m));
            Assert.Equal(Plan4CommitmentStatus.Empty, empty.Status);
            Assert.Null(empty.InvoicedPercent);
            Assert.Null(empty.PaidPercent);
        }

        [Fact]
        public void Commitment_OverInvoicedRaisesCeiling()
        {
            var line = Plan4CommitmentLedger.Calculate(
                Commitment("C6", 500m, 650m, 200m));
            Assert.Equal(150m, line.OverInvoicedAmount);
            Assert.Equal(0m, line.UninvoicedRemaining);
            Assert.Equal(450m, line.InvoicedOutstanding);
            Assert.Equal(450m, line.RemainingObligation);
            Assert.Equal<decimal?>(130m, line.InvoicedPercent);
            Assert.Equal(Plan4CommitmentStatus.OverInvoiced, line.Status);
        }

        [Fact]
        public void Commitment_OverPaidBeyondCeiling_SettledWithExcess()
        {
            var line = Plan4CommitmentLedger.Calculate(
                Commitment("C7", 500m, 650m, 700m));
            Assert.Equal(50m, line.OverPaidAmount);
            Assert.Equal(0m, line.RemainingObligation);
            Assert.Equal(Plan4CommitmentStatus.Settled, line.Status);
            Assert.True(line.Flags.HasFlag(Plan4CommitmentFlags.Settled));
        }

        [Fact]
        public void Commitment_RemainingIdentityHoldsAcrossShapes()
        {
            var shapes = new[]
            {
                (1000m, 400m, 150m), (1000m, 0m, 300m),
                (500m, 650m, 200m), (500m, 650m, 700m),
                (0m, 100m, 40m), (800m, 800m, 800m)
            };
            foreach (var (committed, invoiced, paid) in shapes)
            {
                var line = Plan4CommitmentLedger.Calculate(
                    Commitment("CX", committed, invoiced, paid));
                Assert.Equal(
                    Math.Max(0m, line.UninvoicedRemaining
                        + line.InvoicedOutstanding - line.AdvanceAmount),
                    line.RemainingObligation);
            }
        }

        [Fact]
        public void Commitment_SummarySeparatesDirectionAndCurrency()
        {
            var result = Plan4CommitmentLedger.Summarize(new[]
            {
                Commitment("A", 1000m, 400m, 150m),
                Commitment("B", 500m, 650m, 200m),
                Commitment("A", 2000m, 500m, 500m,
                    Plan4FinanceDirection.Receivable),
                Commitment("D", 300m, 0m, 0m,
                    Plan4FinanceDirection.Payable, "usd")
            });
            Assert.Equal(3, result.Summaries.Count);
            // Receivable أولًا (قيمة التعداد صفر)، ثم Payable بالعملة.
            Assert.Equal(Plan4FinanceDirection.Receivable,
                result.Summaries[0].Direction);
            var payableEgp = result.Summaries[1];
            Assert.Equal("EGP", payableEgp.Currency);
            Assert.Equal(1500m, payableEgp.TotalCommitted);
            Assert.Equal(1050m, payableEgp.TotalInvoiced);
            Assert.Equal(350m, payableEgp.TotalPaid);
            Assert.Equal(600m, payableEgp.TotalUninvoicedRemaining);
            Assert.Equal(700m, payableEgp.TotalInvoicedOutstanding);
            Assert.Equal(150m, payableEgp.TotalOverInvoiced);
            Assert.Equal(1300m, payableEgp.TotalRemainingObligation);
            Assert.Equal("USD", result.Summaries[2].Currency);
            Assert.Contains(result.Warnings,
                w => w.Contains("يتجاوز الالتزام"));
        }

        [Fact]
        public void Commitment_InvalidInputsThrow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Plan4CommitmentLedger.Calculate(
                    Commitment("N", -1m, 0m, 0m)));
            Assert.Throws<ArgumentException>(() =>
                Plan4CommitmentLedger.Calculate(
                    Commitment("N", 1m, 0m, 0m, currency: " ")));
            Assert.Throws<ArgumentException>(() =>
                Plan4CommitmentLedger.Summarize(new[]
                {
                    Commitment("DUP", 1m, 0m, 0m),
                    Commitment("DUP", 2m, 0m, 0m)
                }));
            // نفس المعرّف في الاتجاهين ليس تكرارًا.
            var ok = Plan4CommitmentLedger.Summarize(new[]
            {
                Commitment("SAME", 1m, 0m, 0m),
                Commitment("SAME", 1m, 0m, 0m,
                    Plan4FinanceDirection.Receivable)
            });
            Assert.Equal(2, ok.Summaries.Count);
        }

        // ---------- أعمار AR/AP ----------

        private static Plan4OpenItemInput OpenItem(
            string id, decimal original, decimal paid, int daysPastDue,
            string partyId = "P-1",
            Plan4FinanceDirection direction = Plan4FinanceDirection.Receivable,
            string currency = "EGP",
            DateOnly? invoiceDate = null) => new()
            {
                Id = id,
                PartyId = partyId,
                PartyName = "طرف " + partyId,
                Direction = direction,
                Currency = currency,
                InvoiceDate = invoiceDate ?? AsOf.AddDays(-200),
                DueDate = AsOf.AddDays(-daysPastDue),
                OriginalAmount = original,
                PaidAmount = paid
            };

        [Fact]
        public void Aging_BucketBoundariesAreInclusive()
        {
            var days = new[] { -5, 0, 1, 30, 31, 60, 61, 90, 91, 180, 181 };
            var items = days
                .Select((d, i) => OpenItem("I" + i, 100m, 0m, d))
                .ToArray();
            var summary = Plan4AgingReport.Build(items, AsOf)
                .Summaries.Single();
            Assert.Equal(6, summary.Buckets.Count);
            Assert.Equal(200m, summary.Buckets[0].Amount); // مستقبل + اليوم
            Assert.Equal(200m, summary.Buckets[1].Amount); // 1 و30
            Assert.Equal(200m, summary.Buckets[2].Amount); // 31 و60
            Assert.Equal(200m, summary.Buckets[3].Amount); // 61 و90
            Assert.Equal(200m, summary.Buckets[4].Amount); // 91 و180
            Assert.Equal(100m, summary.Buckets[5].Amount); // 181
            Assert.Equal(1100m, summary.TotalOutstanding);
            Assert.Equal(200m, summary.NotYetDueAmount);
            Assert.Equal(900m, summary.OverdueAmount);
            Assert.Equal(181, summary.OldestDaysPastDue);
            Assert.Equal(18.18m, summary.Buckets[0].PercentOfOutstanding);
            Assert.Equal(9.09m, summary.Buckets[5].PercentOfOutstanding);
            Assert.Equal("غير مستحق بعد", summary.Buckets[0].Label);
            Assert.Equal("أكثر من 180 يوم", summary.Buckets[5].Label);
        }

        [Fact]
        public void Aging_PartialPaymentAgesOnlyOutstanding()
        {
            var summary = Plan4AgingReport.Build(new[]
            {
                OpenItem("P", 1000m, 400m, 45)
            }, AsOf).Summaries.Single();
            Assert.Equal(600m, summary.TotalOutstanding);
            Assert.Equal(600m, summary.Buckets[2].Amount);
            Assert.Equal(1, summary.OpenCount);
        }

        [Fact]
        public void Aging_SettledAndCreditStayOutOfBuckets()
        {
            var summary = Plan4AgingReport.Build(new[]
            {
                OpenItem("S", 500m, 500m, 90),
                OpenItem("CR", 300m, 450m, 90),
                OpenItem("O", 200m, 0m, 10)
            }, AsOf).Summaries.Single();
            Assert.Equal(200m, summary.TotalOutstanding);
            Assert.Equal(1, summary.SettledCount);
            Assert.Equal(150m, summary.CreditBalanceAmount);
            Assert.Equal(1, summary.CreditBalanceCount);
        }

        [Fact]
        public void Aging_PartySubtotalsAlignWithBuckets()
        {
            var summary = Plan4AgingReport.Build(new[]
            {
                OpenItem("1", 300m, 0m, 10, partyId: "A"),
                OpenItem("2", 100m, 0m, 100, partyId: "A"),
                OpenItem("3", 500m, 0m, -3, partyId: "B")
            }, AsOf).Summaries.Single();
            Assert.Equal(2, summary.Parties.Count);
            Assert.Equal("B", summary.Parties[0].PartyId); // الأكبر أولًا
            var a = summary.Parties[1];
            Assert.Equal(400m, a.TotalOutstanding);
            Assert.Equal(400m, a.OverdueAmount);
            Assert.Equal(300m, a.BucketAmounts[1]);
            Assert.Equal(100m, a.BucketAmounts[4]);
            Assert.Equal(summary.Buckets.Count, a.BucketAmounts.Count);
        }

        [Fact]
        public void Aging_WeightedAverageDaysPastDue()
        {
            var summary = Plan4AgingReport.Build(new[]
            {
                OpenItem("1", 300m, 0m, 10),
                OpenItem("2", 100m, 0m, 50),
                OpenItem("3", 400m, 0m, -20)
            }, AsOf).Summaries.Single();
            // (300*10 + 100*50 + 400*0) / 800 = 10
            Assert.Equal(10m, summary.WeightedAverageDaysPastDue);
        }

        [Fact]
        public void Aging_InvoiceDateBasisDiffersFromDueDate()
        {
            var item = OpenItem("B", 100m, 0m, -10,
                invoiceDate: AsOf.AddDays(-100));
            var byDue = Plan4AgingReport.Build(new[] { item }, AsOf)
                .Summaries.Single();
            Assert.Equal(100m, byDue.Buckets[0].Amount);
            var byInvoice = Plan4AgingReport.Build(
                new[] { item }, AsOf, Plan4AgingBasis.InvoiceDate)
                .Summaries.Single();
            Assert.Equal(100m, byInvoice.Buckets[4].Amount); // 91–180
        }

        [Fact]
        public void Aging_CustomBoundsAndInvalidBounds()
        {
            var summary = Plan4AgingReport.Build(new[]
            {
                OpenItem("1", 10m, 0m, 7),
                OpenItem("2", 10m, 0m, 8),
                OpenItem("3", 10m, 0m, 15)
            }, AsOf, bucketUpperBounds: new[] { 7, 14 })
                .Summaries.Single();
            Assert.Equal(4, summary.Buckets.Count);
            Assert.Equal(10m, summary.Buckets[1].Amount);
            Assert.Equal(10m, summary.Buckets[2].Amount);
            Assert.Equal(10m, summary.Buckets[3].Amount);
            Assert.Equal("أكثر من 14 يوم", summary.Buckets[3].Label);

            Assert.Throws<ArgumentException>(() =>
                Plan4AgingReport.Build(
                    Array.Empty<Plan4OpenItemInput>(), AsOf,
                    bucketUpperBounds: Array.Empty<int>()));
            Assert.Throws<ArgumentException>(() =>
                Plan4AgingReport.Build(
                    Array.Empty<Plan4OpenItemInput>(), AsOf,
                    bucketUpperBounds: new[] { 30, 30 }));
            // حد صفر/سالب: ArgumentOutOfRange لا Argument عام
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Plan4AgingReport.Build(
                    Array.Empty<Plan4OpenItemInput>(), AsOf,
                    bucketUpperBounds: new[] { 0 }));
        }

        [Fact]
        public void Aging_WarningsAndSeparationAndDuplicates()
        {
            var result = Plan4AgingReport.Build(new[]
            {
                OpenItem("F", 100m, 0m, -30,
                    invoiceDate: AsOf.AddDays(5)),
                OpenItem("F", 100m, 0m, 5,
                    direction: Plan4FinanceDirection.Payable),
                OpenItem("U", 100m, 0m, 5, currency: "USD")
            }, AsOf);
            Assert.Equal(3, result.Summaries.Count);
            Assert.Contains(result.Warnings,
                w => w.Contains("بعد تاريخ القياس"));

            Assert.Throws<ArgumentException>(() =>
                Plan4AgingReport.Build(new[]
                {
                    OpenItem("DUP", 1m, 0m, 1),
                    OpenItem("DUP", 1m, 0m, 1)
                }, AsOf));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Plan4AgingReport.Build(new[]
                {
                    OpenItem("NEG", -1m, 0m, 1)
                }, AsOf));
        }

        // ---------- الاحتجاز ----------

        private static Plan4RetentionInput Retention(
            string id, decimal withheld, decimal released, decimal forfeited,
            int releaseInDays,
            Plan4FinanceDirection direction = Plan4FinanceDirection.Receivable,
            string currency = "EGP") => new()
            {
                Id = id,
                PartyId = "P-1",
                PartyName = "طرف",
                Direction = direction,
                Currency = currency,
                WithheldAmount = withheld,
                ReleasedAmount = released,
                ForfeitedAmount = forfeited,
                ReleaseDueDate = AsOf.AddDays(releaseInDays)
            };

        [Fact]
        public void Retention_ComputeWithholdingPercentRoundingAndCap()
        {
            Assert.Equal(10000m,
                Plan4RetentionLedger.ComputeWithholding(100000m, 10m));
            Assert.Equal(33.33m,
                Plan4RetentionLedger.ComputeWithholding(333.33m, 10m));
            // 1.005 تقرب بعيدًا عن الصفر إلى 1.01
            Assert.Equal(1.01m,
                Plan4RetentionLedger.ComputeWithholding(10.05m, 10m));
            // سقف تراكمي: تبقى 2000 فقط قبل بلوغ 50000
            Assert.Equal(2000m, Plan4RetentionLedger.ComputeWithholding(
                100000m, 10m, alreadyWithheldAmount: 48000m,
                cumulativeCapAmount: 50000m));
            Assert.Equal(0m, Plan4RetentionLedger.ComputeWithholding(
                100000m, 10m, alreadyWithheldAmount: 50000m,
                cumulativeCapAmount: 50000m));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Plan4RetentionLedger.ComputeWithholding(100m, 101m));
        }

        [Fact]
        public void Retention_ReleaseScheduleSumsExactly()
        {
            var schedule = Plan4RetentionLedger.BuildReleaseSchedule(
                100m, new[]
                {
                    new Plan4RetentionTranche(33.34m, AsOf.AddDays(365), "نهائي"),
                    new Plan4RetentionTranche(33.33m, AsOf, "ابتدائي"),
                    new Plan4RetentionTranche(33.33m, AsOf.AddDays(180), "وسط")
                });
            Assert.Equal("ابتدائي", schedule[0].Label); // مرتب بالتاريخ
            Assert.Equal(100m, schedule.Sum(t => t.Amount));
            Assert.Equal(33.34m, schedule[2].Amount);

            // باقي التقريب على الشريحة الأخيرة: 5.01 + 5.00 = 10.01
            var halves = Plan4RetentionLedger.BuildReleaseSchedule(
                10.01m, new[]
                {
                    new Plan4RetentionTranche(50m, AsOf, "أ"),
                    new Plan4RetentionTranche(50m, AsOf.AddDays(30), "ب")
                });
            Assert.Equal(5.01m, halves[0].Amount);
            Assert.Equal(5.00m, halves[1].Amount);
            Assert.Equal(10.01m, halves.Sum(t => t.Amount));

            Assert.Throws<ArgumentException>(() =>
                Plan4RetentionLedger.BuildReleaseSchedule(100m, new[]
                {
                    new Plan4RetentionTranche(60m, AsOf, "أ")
                }));
            Assert.Throws<ArgumentException>(() =>
                Plan4RetentionLedger.BuildReleaseSchedule(
                    100m, Array.Empty<Plan4RetentionTranche>()));
        }

        [Fact]
        public void Retention_HeldDueTodayAndOverdue()
        {
            var held = Plan4RetentionLedger.Calculate(
                Retention("R1", 10000m, 0m, 0m, 90), AsOf);
            Assert.Equal(10000m, held.OutstandingAmount);
            Assert.Equal(0m, held.ReleasableNowAmount);
            Assert.Equal(10000m, held.NotYetReleasableAmount);
            Assert.Equal(Plan4RetentionStatus.Held, held.Status);

            var dueToday = Plan4RetentionLedger.Calculate(
                Retention("R2", 10000m, 2500m, 0m, 0), AsOf);
            Assert.Equal(7500m, dueToday.ReleasableNowAmount);
            Assert.Equal(0, dueToday.DaysOverdueForRelease);
            Assert.Equal(
                Plan4RetentionStatus.PartiallyReleased, dueToday.Status);

            var overdue = Plan4RetentionLedger.Calculate(
                Retention("R3", 10000m, 4000m, 1000m, -20), AsOf);
            Assert.Equal(5000m, overdue.OutstandingAmount);
            Assert.Equal(5000m, overdue.ReleasableNowAmount);
            Assert.Equal(20, overdue.DaysOverdueForRelease);
            Assert.Equal(
                Plan4RetentionStatus.OverdueForRelease, overdue.Status);
        }

        [Fact]
        public void Retention_ClosedAndOverReleased()
        {
            var closed = Plan4RetentionLedger.Calculate(
                Retention("R4", 10000m, 9000m, 1000m, -5), AsOf);
            Assert.Equal(0m, closed.OutstandingAmount);
            Assert.Equal(Plan4RetentionStatus.Closed, closed.Status);

            var over = Plan4RetentionLedger.Calculate(
                Retention("R5", 10000m, 11000m, 0m, -5), AsOf);
            Assert.Equal(1000m, over.OverReleasedAmount);
            Assert.Equal(0m, over.OutstandingAmount);
            Assert.Equal(Plan4RetentionStatus.OverReleased, over.Status);
        }

        [Fact]
        public void Retention_SummaryTotalsNextReleaseAndSeparation()
        {
            var result = Plan4RetentionLedger.Summarize(new[]
            {
                Retention("A", 10000m, 4000m, 1000m, -20),
                Retention("B", 6000m, 0m, 0m, 60),
                Retention("C", 3000m, 0m, 0m, 30),
                Retention("D", 8000m, 8000m, 0m, -1,
                    Plan4FinanceDirection.Payable)
            }, AsOf);
            Assert.Equal(2, result.Summaries.Count);
            var receivable = result.Summaries[0];
            Assert.Equal(Plan4FinanceDirection.Receivable,
                receivable.Direction);
            Assert.Equal(19000m, receivable.TotalWithheld);
            Assert.Equal(4000m, receivable.TotalReleased);
            Assert.Equal(1000m, receivable.TotalForfeited);
            Assert.Equal(14000m, receivable.TotalOutstanding);
            Assert.Equal(5000m, receivable.TotalReleasableNow);
            Assert.Equal(9000m, receivable.TotalNotYetReleasable);
            Assert.Equal(5000m, receivable.TotalOverdueForRelease);
            Assert.Equal(1, receivable.OverdueForReleaseCount);
            Assert.Equal<DateOnly?>(AsOf.AddDays(30), receivable.NextReleaseDate);

            Assert.Throws<ArgumentException>(() =>
                Plan4RetentionLedger.Summarize(new[]
                {
                    Retention("DUP", 1m, 0m, 0m, 1),
                    Retention("DUP", 1m, 0m, 0m, 1)
                }, AsOf));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Plan4RetentionLedger.Calculate(
                    Retention("NEG", -1m, 0m, 0m, 1), AsOf));
        }
    }
}
