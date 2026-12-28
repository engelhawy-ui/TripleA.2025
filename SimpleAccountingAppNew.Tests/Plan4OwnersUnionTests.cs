using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مسار 15/20: صناديق اتحاد الملاك (تشغيل/
    /// احتياطي/وديعة)، إيصال مرقّم يوزَّع على أقدم مطالبة
    /// والباقي دفع مقدم، عكس إيصال، وأعمار متأخرات.
    /// منطق نقي وبيانات اصطناعية فقط — لا قاعدة ولا حقيقي.
    /// </summary>
    public class Plan4OwnersUnionTests
    {
        private static OwnersUnionFundLedger Ledger(
            IReadOnlyDictionary<OwnersFundKind, decimal>? opening = null,
            int firstSequence = 1) =>
            new("assoc-test", "OU", firstSequence, opening);

        private static DateTime D(int year, int month, int day) =>
            new(year, month, day);

        // ---------- توزيع أقدم مطالبة أولًا ----------
        [Fact]
        public void Receipt_AllocatesOldestDueFirst_AcrossFunds()
        {
            var ledger = Ledger();
            // إدخال بترتيب عكسي للاستحقاق عمدًا
            ledger.AddClaim("C-MAR", "U1", OwnersFundKind.Operating,
                "صيانة مارس", 300m, D(2027, 3, 1), D(2027, 2, 20));
            ledger.AddClaim("C-JAN", "U1", OwnersFundKind.Reserve,
                "دفعة احتياطي يناير", 500m, D(2027, 1, 1), D(2026, 12, 20));
            ledger.AddClaim("C-FEB", "U1", OwnersFundKind.Operating,
                "صيانة فبراير", 400m, D(2027, 2, 1), D(2027, 1, 20));

            var receipt = ledger.IssueReceipt(
                "U1", 1000m, D(2027, 2, 15), method: "تحويل");

            Assert.Equal("OU-2027-000001", receipt.Number);
            Assert.Equal(
                new[] { "C-JAN", "C-FEB", "C-MAR" },
                receipt.Allocations.Select(a => a.ClaimId).ToArray());
            Assert.Equal(
                new[] { 500m, 400m, 100m },
                receipt.Allocations.Select(a => a.Amount).ToArray());
            Assert.Equal(0m, receipt.AdvanceOriginalAmount);
            Assert.Equal(OwnersClaimStatus.Paid,
                ledger.Claim("C-JAN").Status);
            var march = ledger.Claim("C-MAR");
            Assert.Equal(200m, march.Remaining);
            Assert.Equal(OwnersClaimStatus.PartiallyPaid, march.Status);
            // نقد كل جزء في صندوق مطالبته
            Assert.Equal(500m,
                ledger.FundBalance(OwnersFundKind.Reserve).Balance);
            Assert.Equal(500m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);
            Assert.Equal(0m,
                ledger.FundBalance(OwnersFundKind.Deposit).Balance);
        }

        [Fact]
        public void Receipt_RemainderIsAdvance_AppliedToLaterSameFundClaimOnly()
        {
            var ledger = Ledger();
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة يناير", 300m, D(2027, 1, 1), D(2026, 12, 20));
            var receipt = ledger.IssueReceipt("U1", 1000m, D(2027, 1, 10));
            Assert.Equal(700m, receipt.AdvanceOriginalAmount);
            Assert.Equal(700m, receipt.AdvanceRemaining);

            // لا يعبر صندوقًا آخر ولا وحدة أخرى
            var reserve = ledger.AddClaim("C2", "U1",
                OwnersFundKind.Reserve, "احتياطي", 200m,
                D(2027, 2, 1), D(2027, 1, 20));
            Assert.Equal(200m, reserve.Remaining);
            var otherUnit = ledger.AddClaim("C3", "U2",
                OwnersFundKind.Operating, "صيانة وحدة أخرى", 100m,
                D(2027, 2, 1), D(2027, 1, 20));
            Assert.Equal(100m, otherUnit.Remaining);

            // نفس الوحدة والصندوق: يطبَّق فورًا
            var february = ledger.AddClaim("C4", "U1",
                OwnersFundKind.Operating, "صيانة فبراير", 500m,
                D(2027, 2, 1), D(2027, 1, 25));
            Assert.Equal(0m, february.Remaining);
            Assert.Equal(OwnersClaimStatus.Paid, february.Status);
            var after = ledger.Receipt(receipt.Number);
            Assert.Equal(200m, after.AdvanceRemaining);
            Assert.Contains(after.Allocations, a =>
                a.ClaimId == "C4"
                && a.Source == OwnersAllocationSource.Advance
                && a.Amount == 500m);
        }

        [Fact]
        public void Advance_ConsumedOldestReceiptFirst()
        {
            var ledger = Ledger();
            var first = ledger.IssueReceipt("U1", 300m, D(2027, 1, 5));
            var second = ledger.IssueReceipt("U1", 300m, D(2027, 1, 6));
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة", 400m, D(2027, 2, 1), D(2027, 1, 20));

            var advances = ledger.Advances("U1");
            Assert.Equal(0m, advances.Single(
                a => a.ReceiptNumber == first.Number).Remaining);
            Assert.Equal(300m, advances.Single(
                a => a.ReceiptNumber == first.Number).AppliedAmount);
            Assert.Equal(200m, advances.Single(
                a => a.ReceiptNumber == second.Number).Remaining);
        }

        [Fact]
        public void DepositAdvance_Segregated_AndRefundableToOwner()
        {
            var ledger = Ledger();
            var receipt = ledger.IssueReceipt("U1", 2000m, D(2027, 1, 5),
                OwnersFundKind.Deposit, method: "تحويل");
            Assert.Equal(2000m, receipt.AdvanceRemaining);
            Assert.Equal(2000m,
                ledger.FundBalance(OwnersFundKind.Deposit).Balance);

            // مطالبة تشغيل لا تمس الوديعة
            var operating = ledger.AddClaim("C1", "U1",
                OwnersFundKind.Operating, "صيانة", 800m,
                D(2027, 2, 1), D(2027, 1, 20));
            Assert.Equal(800m, operating.Remaining);
            // مطالبة وديعة تطبّق منها
            var depositClaim = ledger.AddClaim("C2", "U1",
                OwnersFundKind.Deposit, "وديعة صيانة", 1200m,
                D(2027, 2, 1), D(2027, 1, 20));
            Assert.Equal(0m, depositClaim.Remaining);

            var refund = ledger.RefundAdvance("U1",
                OwnersFundKind.Deposit, 800m, D(2027, 6, 1),
                "رد باقي الوديعة عند انتهاء التعاقد");
            Assert.Equal(new[] { receipt.Number },
                refund.SourceReceiptNumbers.ToArray());
            Assert.Equal(1200m,
                ledger.FundBalance(OwnersFundKind.Deposit).Balance);
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.RefundAdvance("U1", OwnersFundKind.Deposit,
                    1m, D(2027, 6, 2), "رد إضافي"));
        }

        // ---------- ترقيم الإيصالات ----------
        [Fact]
        public void ReceiptNumbers_SequentialPerYear_NeverReused()
        {
            var ledger = Ledger(firstSequence: 41);
            var first = ledger.IssueReceipt("U1", 100m, D(2027, 1, 5));
            Assert.Equal("OU-2027-000041", first.Number);

            // فشل تحقق لا يحرق رقمًا
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.IssueReceipt("U1", 0m, D(2027, 1, 6)));
            var second = ledger.IssueReceipt("U1", 100m, D(2027, 1, 6));
            Assert.Equal("OU-2027-000042", second.Number);

            var reversal = ledger.ReverseReceipt(first.Number,
                D(2027, 1, 7), "تحصيل مكرر");
            Assert.Equal("OU-REV-2027-000001", reversal.ReversalNumber);
            // الرقم المعكوس لا يُعاد استخدامه
            var third = ledger.IssueReceipt("U1", 100m, D(2027, 1, 8));
            Assert.Equal("OU-2027-000043", third.Number);
            // سنة جديدة تبدأ من 1
            var nextYear = ledger.IssueReceipt("U1", 100m, D(2028, 1, 5));
            Assert.Equal("OU-2028-000001", nextYear.Number);
        }

        [Fact]
        public void Receipt_IdempotencyKey_SameRequestSameReceipt()
        {
            var ledger = Ledger();
            var first = ledger.IssueReceipt("U1", 500m, D(2027, 1, 5),
                idempotencyKey: "req-1");
            var again = ledger.IssueReceipt("U1", 500m, D(2027, 1, 5),
                idempotencyKey: "req-1");
            Assert.Equal(first.Number, again.Number);
            Assert.Equal(500m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.IssueReceipt("U1", 600m, D(2027, 1, 5),
                    idempotencyKey: "req-1"));
        }

        // ---------- عكس الإيصال ----------
        [Fact]
        public void Reverse_ReopensClaims_AndVoidsAppliedAdvance()
        {
            var ledger = Ledger();
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة يناير", 400m, D(2027, 1, 1), D(2026, 12, 20));
            var receipt = ledger.IssueReceipt("U1", 1000m, D(2027, 1, 10));
            ledger.AddClaim("C2", "U1", OwnersFundKind.Operating,
                "صيانة فبراير", 600m, D(2027, 2, 1), D(2027, 1, 25));
            Assert.Equal(0m, ledger.Claim("C2").Remaining);

            var reversal = ledger.ReverseReceipt(receipt.Number,
                D(2027, 3, 1), "شيك مرتجع");
            Assert.Equal(1000m, reversal.Amount);
            Assert.Equal(400m, ledger.Claim("C1").Remaining);
            Assert.Equal(600m, ledger.Claim("C2").Remaining);
            Assert.Equal(OwnersClaimStatus.Open, ledger.Claim("C1").Status);
            Assert.Equal(0m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);

            var reversed = ledger.Receipt(receipt.Number);
            Assert.True(reversed.IsReversed);
            Assert.Equal(0m, reversed.AdvanceRemaining);
            Assert.All(reversed.Allocations,
                a => Assert.True(a.IsReversed));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.ReverseReceipt(receipt.Number,
                    D(2027, 3, 2), "عكس ثانٍ"));
        }

        [Fact]
        public void Reverse_BlockedWhenAdvanceAlreadyRefunded()
        {
            var ledger = Ledger();
            var receipt = ledger.IssueReceipt("U1", 500m, D(2027, 1, 5),
                OwnersFundKind.Deposit);
            ledger.RefundAdvance("U1", OwnersFundKind.Deposit, 100m,
                D(2027, 2, 1), "رد جزئي");
            var ex = Assert.Throws<OwnersUnionFundException>(() =>
                ledger.ReverseReceipt(receipt.Number,
                    D(2027, 2, 2), "خطأ"));
            Assert.Contains("رُدّ", ex.Message);
        }

        [Fact]
        public void Reverse_BlockedWhenRestrictedFundCashSpent()
        {
            var ledger = Ledger();
            ledger.AddClaim("C1", "U1", OwnersFundKind.Reserve,
                "احتياطي أسانسير", 1000m, D(2027, 1, 1), D(2026, 12, 20));
            var receipt = ledger.IssueReceipt("U1", 1000m, D(2027, 1, 10));
            ledger.RecordExpense(OwnersFundKind.Reserve, 900m,
                D(2027, 1, 20), "إصلاح أسانسير");

            var ex = Assert.Throws<OwnersUnionFundException>(() =>
                ledger.ReverseReceipt(receipt.Number,
                    D(2027, 1, 25), "شيك مرتجع"));
            Assert.Contains("سيُسلب", ex.Message);
            // لا شيء تغيّر: المطالبة مسددة والرصيد كما هو
            Assert.Equal(0m, ledger.Claim("C1").Remaining);
            Assert.Equal(100m,
                ledger.FundBalance(OwnersFundKind.Reserve).Balance);
        }

        // ---------- قواعد الصناديق ----------
        [Fact]
        public void Funds_RestrictedNeverNegative_DepositNeverSpentOrTransferred()
        {
            var ledger = Ledger(new Dictionary<OwnersFundKind, decimal>
            {
                [OwnersFundKind.Operating] = 1000m,
                [OwnersFundKind.Reserve] = 500m,
                [OwnersFundKind.Deposit] = 300m
            });
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.RecordExpense(OwnersFundKind.Reserve, 600m,
                    D(2027, 1, 10), "إصلاح كبير"));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.RecordExpense(OwnersFundKind.Deposit, 10m,
                    D(2027, 1, 10), "مصروف من الوديعة"));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.Transfer(OwnersFundKind.Deposit,
                    OwnersFundKind.Operating, 100m, D(2027, 1, 10),
                    "تغطية عجز"));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.Transfer(OwnersFundKind.Reserve,
                    OwnersFundKind.Reserve, 100m, D(2027, 1, 10), "سبب"));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.Transfer(OwnersFundKind.Reserve,
                    OwnersFundKind.Operating, 100m, D(2027, 1, 10), " "));

            // التشغيل وحده قد يسلب ويظهر كما هو
            ledger.RecordExpense(OwnersFundKind.Operating, 1500m,
                D(2027, 1, 15), "صيانة طارئة");
            Assert.Equal(-500m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);
            // لا احتياطي وهمي من تشغيل سالب
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.Transfer(OwnersFundKind.Operating,
                    OwnersFundKind.Reserve, 100m, D(2027, 1, 16),
                    "تكوين احتياطي"));
            // تحويل مشروع بقرار مكتوب
            ledger.Transfer(OwnersFundKind.Reserve,
                OwnersFundKind.Operating, 200m, D(2027, 1, 20),
                "قرار مجلس الإدارة بتغطية عجز التشغيل");
            Assert.Equal(300m,
                ledger.FundBalance(OwnersFundKind.Reserve).Balance);
            Assert.Equal(-300m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);
            Assert.Equal(300m,
                ledger.FundBalance(OwnersFundKind.Deposit).Balance);
        }

        [Fact]
        public void OpeningBalance_RestrictedNegativeRefused()
        {
            Assert.Throws<OwnersUnionFundException>(() => Ledger(
                new Dictionary<OwnersFundKind, decimal>
                {
                    [OwnersFundKind.Reserve] = -1m
                }));
            var ledger = Ledger(new Dictionary<OwnersFundKind, decimal>
            {
                [OwnersFundKind.Operating] = -250m
            });
            Assert.Equal(-250m,
                ledger.FundBalance(OwnersFundKind.Operating).Balance);
        }

        [Fact]
        public void FundBalance_ComponentsReconcileToBalance()
        {
            var ledger = Ledger(new Dictionary<OwnersFundKind, decimal>
            {
                [OwnersFundKind.Operating] = 100m
            });
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة", 400m, D(2027, 1, 1), D(2026, 12, 20));
            var receipt = ledger.IssueReceipt("U1", 1000m, D(2027, 1, 10));
            ledger.RecordExpense(OwnersFundKind.Operating, 250m,
                D(2027, 1, 15), "نظافة");
            ledger.Transfer(OwnersFundKind.Operating,
                OwnersFundKind.Reserve, 300m, D(2027, 1, 20),
                "تكوين احتياطي");
            ledger.RefundAdvance("U1", OwnersFundKind.Operating, 100m,
                D(2027, 1, 25), "رد دفع مقدم زائد");

            var operating = ledger.FundBalance(OwnersFundKind.Operating);
            Assert.Equal(100m, operating.OpeningBalance);
            Assert.Equal(1000m, operating.ReceiptsIn);
            Assert.Equal(250m, operating.ExpensesOut);
            Assert.Equal(300m, operating.TransfersOut);
            Assert.Equal(100m, operating.AdvanceRefundsOut);
            Assert.Equal(
                operating.OpeningBalance + operating.ReceiptsIn
                - operating.ReversalsOut + operating.TransfersIn
                - operating.TransfersOut - operating.ExpensesOut
                - operating.AdvanceRefundsOut,
                operating.Balance);
            Assert.Equal(450m, operating.Balance);
            Assert.Equal(300m,
                ledger.FundBalance(OwnersFundKind.Reserve).Balance);
            Assert.Equal(500m, ledger.Receipt(receipt.Number)
                .AdvanceRemaining);
        }

        // ---------- أعمار المتأخرات ----------
        [Fact]
        public void ArrearsAging_BucketBoundariesAndTotals()
        {
            var ledger = Ledger();
            // تاريخ التقرير 2027-04-01
            void Claim(string id, decimal amount, DateTime due) =>
                ledger.AddClaim(id, "U1", OwnersFundKind.Operating,
                    "مطالبة " + id, amount, due, due.AddDays(-10),
                    unitLabel: "شقة 101");
            Claim("DUE-TODAY", 10m, D(2027, 4, 1));   // 0 يوم
            Claim("FUTURE", 90m, D(2027, 4, 15));     // غير مستحق
            Claim("D1", 20m, D(2027, 3, 31));         // يوم
            Claim("D30", 30m, D(2027, 3, 2));         // 30 يومًا
            Claim("D31", 40m, D(2027, 3, 1));         // 31
            Claim("D60", 50m, D(2027, 1, 31));        // 60
            Claim("D61", 60m, D(2027, 1, 30));        // 61
            Claim("D90", 70m, D(2027, 1, 1));         // 90
            Claim("D91", 80m, D(2026, 12, 31));       // 91
            // مسددة وملغاة خارج التقرير
            ledger.AddClaim("PAID", "U2", OwnersFundKind.Operating,
                "مسددة", 999m, D(2026, 12, 1), D(2026, 11, 20));
            ledger.IssueReceipt("U2", 999m, D(2026, 12, 5));
            ledger.AddClaim("CANCELLED", "U2", OwnersFundKind.Operating,
                "ملغاة", 555m, D(2026, 12, 1), D(2026, 11, 20));
            ledger.CancelClaim("CANCELLED", "صدرت بالخطأ");

            var aging = ledger.ArrearsAging(D(2027, 4, 1));
            Assert.Equal(100m, aging.Totals.NotYetDue);
            Assert.Equal(50m, aging.Totals.Days1To30);
            Assert.Equal(90m, aging.Totals.Days31To60);
            Assert.Equal(130m, aging.Totals.Days61To90);
            Assert.Equal(80m, aging.Totals.Over90Days);
            Assert.Equal(450m, aging.TotalRemaining);
            Assert.Equal(350m, aging.TotalOverdue);
            Assert.Equal(7, aging.OverdueClaimCount);
            Assert.Equal(D(2026, 12, 31), aging.OldestDueDate!.Value);

            var row = Assert.Single(aging.Rows);
            Assert.Equal("U1", row.UnitId);
            Assert.Equal("شقة 101", row.UnitLabel);
            Assert.Equal(9, row.OpenClaimCount);
            Assert.Equal(7, row.OverdueClaimCount);
            Assert.Equal(91, row.MaxDaysOverdue);
            Assert.Equal(aging.Totals.Total, row.Buckets.Total);
        }

        [Fact]
        public void ArrearsAging_PartialPaymentAgesRemainingOnly()
        {
            var ledger = Ledger();
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة قديمة", 1000m, D(2027, 1, 1), D(2026, 12, 20));
            ledger.IssueReceipt("U1", 400m, D(2027, 1, 20));
            var aging = ledger.ArrearsAging(D(2027, 2, 15), "U1");
            // 45 يوم تأخر على المتبقي 600 فقط
            Assert.Equal(600m, aging.Totals.Days31To60);
            Assert.Equal(600m, aging.TotalOverdue);
        }

        // ---------- تحقق ومواقف ونص إيصال ----------
        [Fact]
        public void Validation_MoneyTwoDecimals_DuplicateClaim_CancelRules()
        {
            var ledger = Ledger();
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                    "صيانة", 100.005m, D(2027, 1, 1), D(2026, 12, 20)));
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة", 100m, D(2027, 1, 1), D(2026, 12, 20));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                    "مكررة", 100m, D(2027, 1, 1), D(2026, 12, 20)));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.AddClaim("C2", "U1", (OwnersFundKind)99,
                    "صندوق مجهول", 100m, D(2027, 1, 1), D(2026, 12, 20)));

            ledger.IssueReceipt("U1", 40m, D(2027, 1, 5));
            Assert.Throws<OwnersUnionFundException>(() =>
                ledger.CancelClaim("C1", "إلغاء بعد سداد"));
            ledger.AddClaim("C3", "U1", OwnersFundKind.Operating,
                "بلا سداد", 50m, D(2027, 2, 1), D(2027, 1, 20));
            var cancelled = ledger.CancelClaim("C3", "صدرت بالخطأ");
            Assert.Equal(OwnersClaimStatus.Cancelled, cancelled.Status);
        }

        [Fact]
        public void UnitPosition_PerFundWithoutNetting_AndReceiptText()
        {
            var ledger = Ledger();
            ledger.AddClaim("C1", "U1", OwnersFundKind.Operating,
                "صيانة يناير", 300m, D(2027, 1, 1), D(2026, 12, 20),
                unitLabel: "شقة 101");
            ledger.AddClaim("C2", "U1", OwnersFundKind.Reserve,
                "احتياطي يناير", 200m, D(2027, 1, 15), D(2026, 12, 20));
            var receipt = ledger.IssueReceipt("U1", 700m, D(2027, 1, 20),
                method: "نقدي", reference: "REF-9");

            var position = ledger.UnitPosition("U1", D(2027, 2, 1));
            var operating = position.Funds.Single(
                f => f.FundKind == OwnersFundKind.Operating);
            Assert.Equal(300m, operating.Charged);
            Assert.Equal(0m, operating.Remaining);
            Assert.Equal(200m, operating.AdvanceRemaining);
            var reserve = position.Funds.Single(
                f => f.FundKind == OwnersFundKind.Reserve);
            Assert.Equal(200m, reserve.Allocated);
            Assert.Equal(0m, reserve.AdvanceRemaining);
            Assert.Equal(500m, position.TotalCharged);
            Assert.Equal(0m, position.TotalOverdue);
            Assert.Equal(200m, position.TotalAdvanceRemaining);

            string text = OwnersUnionReceiptText.Format(
                receipt, "اتحاد تجريبي", "شقة 101");
            Assert.Contains(receipt.Number, text);
            Assert.Contains("شقة 101", text);
            Assert.Contains("الصندوق الاحتياطي", text);
            Assert.Contains("دفع مقدم محفوظ", text);
            Assert.Contains("700.00", text);
        }
    }
}
