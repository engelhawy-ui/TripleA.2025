using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 9/20: أساس GL نقي معزول — شجرة حسابات، قيد
    /// مزدوج متوازن، أبعاد إلزامية، منع اليدوي على الحساب
    /// الرقابي، وعكس مرتبط. بلا قاعدة بيانات ولا بيانات حية
    /// ولا تفعيل رسمي.
    /// </summary>
    public class Plan4GlTests
    {
        private static readonly DateOnly Jan10 = new(2026, 1, 10);
        private static readonly GlDimensions ClientProject =
            new(ProjectRef: "قطعة 141", ClientRef: "C-09");
        private static readonly GlDimensions Office =
            new(CostCenterRef: "المكتب");

        private static GlLedger NewLedger() =>
            new(GlChartOfAccounts.DefaultProposedChart());

        private static GlJournalEntry Manual(
            string id, params GlJournalLine[] lines) =>
            GlJournalEntry.CreateManual(id, Jan10, "قيد اختبار", lines);

        private static GlJournalEntry PostOk(GlLedger ledger, GlJournalEntry draft)
        {
            Assert.True(ledger.TryPost(draft, out var posted, out var errors),
                string.Join("؛ ", errors));
            return posted!;
        }

        // ---------- شجرة الحسابات ----------

        [Fact]
        public void DefaultChart_IsValid_WithControlAccountsAndDimensions()
        {
            var chart = GlChartOfAccounts.DefaultProposedChart();
            var customers = chart.Find("1103")!;
            Assert.True(customers.IsControl);
            Assert.Equal(GlSubledgerModule.Customers, customers.ControlModule);
            Assert.True(customers.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Client));
            Assert.True(customers.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Project));
            Assert.False(chart.Find("11")!.IsPostable);
            Assert.Equal(GlBalanceSide.Credit, chart.Find("1202")!.NormalSide);
            Assert.Contains(chart.DescendantsOf("1"),
                a => a.Code == "1103");
        }

        [Fact]
        public void Chart_RejectsDuplicateMissingParentAndTypeMismatch()
        {
            var accounts = new[]
            {
                new GlAccount("1", "أصول", GlAccountType.Asset, IsPostable: false),
                new GlAccount("1", "مكرر", GlAccountType.Asset, IsPostable: false),
                new GlAccount("1101", "خزينة", GlAccountType.Asset, "99"),
                new GlAccount("2101", "موردون", GlAccountType.Liability, "1"),
            };
            Assert.False(GlChartOfAccounts.TryCreate(
                accounts, out var chart, out var errors));
            Assert.Null(chart);
            Assert.Contains(errors, e => e.Contains("مكرر"));
            Assert.Contains(errors, e => e.Contains("غير موجود"));
            Assert.Contains(errors, e => e.Contains("مختلف"));
        }

        [Fact]
        public void Chart_RejectsCyclePostableParentAndBadControl()
        {
            var accounts = new[]
            {
                new GlAccount("1", "أ", GlAccountType.Asset, "2", IsPostable: false),
                new GlAccount("2", "ب", GlAccountType.Asset, "1", IsPostable: false),
                new GlAccount("3", "قابل وله ابن", GlAccountType.Asset),
                new GlAccount("31", "ابن", GlAccountType.Asset, "3"),
                new GlAccount("4", "رقابي بلا دفتر", GlAccountType.Asset,
                    IsControl: true),
                new GlAccount("5", "تجميعي رقابي", GlAccountType.Asset,
                    IsPostable: false, IsControl: true,
                    ControlModule: GlSubledgerModule.Customers),
                new GlAccount("6", "غير رقابي بدفتر", GlAccountType.Asset,
                    ControlModule: GlSubledgerModule.Suppliers),
                new GlAccount("7", "تجميعي بأبعاد", GlAccountType.Asset,
                    IsPostable: false,
                    RequiredDimensions: GlDimensionRequirement.Project),
            };
            Assert.False(GlChartOfAccounts.TryCreate(
                accounts, out _, out var errors));
            Assert.Contains(errors, e => e.Contains("دورة"));
            Assert.Contains(errors, e => e.Contains("الورقة فقط"));
            Assert.Contains(errors, e => e.Contains("بلا دفتر مساعد"));
            Assert.Contains(errors, e => e.Contains("غير رقابي"));
            Assert.Contains(errors, e => e.Contains("أبعاد إلزامية"));
        }

        // ---------- القيد المزدوج المتوازن ----------

        [Fact]
        public void BalancedManualEntry_Posts_AndTrialBalanceNetsZero()
        {
            var ledger = NewLedger();
            var posted = PostOk(ledger, Manual("E1",
                GlJournalLine.DebitLine("5102", 5_000m, Office),
                GlJournalLine.CreditLine("1101", 5_000m)));
            Assert.Equal(GlEntryStatus.Posted, posted.Status);
            Assert.Equal(5_000m, ledger.SignedBalance("5102"));
            Assert.Equal(-5_000m, ledger.SignedBalance("1101"));
            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
            // التجميعي يجمع أحفاده.
            Assert.Equal(5_000m, ledger.SignedBalance("5"));
        }

        [Fact]
        public void UnbalancedSingleLineAndBadAmounts_AreRejected()
        {
            var ledger = NewLedger();
            Assert.False(ledger.TryPost(Manual("U1",
                GlJournalLine.DebitLine("5102", 5_000m, Office),
                GlJournalLine.CreditLine("1101", 4_999.99m)),
                out _, out var unbalanced));
            Assert.Contains(unbalanced, e => e.Contains("غير متوازن"));

            Assert.False(ledger.TryPost(Manual("U2",
                GlJournalLine.DebitLine("1101", 100m)),
                out _, out var single));
            Assert.Contains(single, e => e.Contains("سطرين"));

            Assert.False(ledger.TryPost(Manual("U3",
                new GlJournalLine("1101", 100m, 100m),
                GlJournalLine.CreditLine("3101", 0m)),
                out _, out var bothSides));
            Assert.Contains(bothSides, e => e.Contains("جانب واحد"));
            Assert.Contains(bothSides, e => e.Contains("صفري"));

            Assert.False(ledger.TryPost(Manual("U4",
                GlJournalLine.DebitLine("1101", -100m),
                GlJournalLine.CreditLine("3101", -100m)),
                out _, out var negative));
            Assert.Contains(negative, e => e.Contains("سالب"));

            Assert.False(ledger.TryPost(Manual("U5",
                GlJournalLine.DebitLine("1101", 100.001m),
                GlJournalLine.CreditLine("3101", 100.001m)),
                out _, out var scale));
            Assert.Contains(scale, e => e.Contains("منزلتين"));

            Assert.Empty(ledger.Entries);
        }

        [Fact]
        public void UnknownGroupingAndInactiveAccounts_AreRejected()
        {
            var ledger = NewLedger();
            Assert.False(ledger.TryPost(Manual("X1",
                GlJournalLine.DebitLine("9999", 100m),
                GlJournalLine.CreditLine("11", 100m)),
                out _, out var errors));
            Assert.Contains(errors, e => e.Contains("غير موجود"));
            Assert.Contains(errors, e => e.Contains("تجميعي"));

            Assert.True(GlChartOfAccounts.TryCreate(new[]
            {
                new GlAccount("1", "أصول", GlAccountType.Asset, IsPostable: false),
                new GlAccount("1101", "خزينة موقوفة", GlAccountType.Asset, "1",
                    IsActive: false),
                new GlAccount("3", "حقوق", GlAccountType.Equity, IsPostable: false),
                new GlAccount("3101", "رأس مال", GlAccountType.Equity, "3"),
            }, out var chart, out _));
            var inactiveLedger = new GlLedger(chart!);
            Assert.False(inactiveLedger.TryPost(Manual("X2",
                GlJournalLine.DebitLine("1101", 100m),
                GlJournalLine.CreditLine("3101", 100m)),
                out _, out var inactive));
            Assert.Contains(inactive, e => e.Contains("موقوف"));
        }

        [Fact]
        public void DuplicateEntryId_AndReposting_AreRejected()
        {
            var ledger = NewLedger();
            var posted = PostOk(ledger, Manual("E1",
                GlJournalLine.DebitLine("1101", 100m),
                GlJournalLine.CreditLine("3101", 100m)));
            Assert.False(ledger.TryPost(Manual("E1",
                GlJournalLine.DebitLine("1101", 50m),
                GlJournalLine.CreditLine("3101", 50m)),
                out _, out var duplicate));
            Assert.Contains(duplicate, e => e.Contains("مستخدم من قبل"));
            Assert.False(ledger.TryPost(posted, out _, out var repost));
            Assert.Contains(repost, e => e.Contains("ليس مسودة"));
            Assert.Equal(100m, ledger.SignedBalance("1101"));
        }

        // ---------- الأبعاد الإلزامية ----------

        [Fact]
        public void MandatoryDimensions_MissingOrWhitespace_Rejected_PresentPasses()
        {
            var ledger = NewLedger();
            // أتعاب تراخيص تلزم عميلًا ومشروعًا.
            Assert.False(ledger.TryPost(Manual("D1",
                GlJournalLine.DebitLine("1101", 10_000m),
                GlJournalLine.CreditLine("4101", 10_000m,
                    new GlDimensions(ClientRef: "  ", ProjectRef: "قطعة 141"))),
                out _, out var errors));
            Assert.Contains(errors, e => e.Contains("البُعد الإلزامي: العميل"));

            PostOk(ledger, Manual("D2",
                GlJournalLine.DebitLine("1101", 10_000m),
                GlJournalLine.CreditLine("4101", 10_000m, ClientProject)));
            Assert.Equal(-10_000m, ledger.SignedBalance("4101"));
        }

        // ---------- منع اليدوي على الرقابي ----------

        [Fact]
        public void ManualEntry_OnControlAccount_IsForbidden_EvenWithDimensions()
        {
            var ledger = NewLedger();
            Assert.False(ledger.TryPost(Manual("M1",
                GlJournalLine.DebitLine("1103", 50_000m, ClientProject),
                GlJournalLine.CreditLine("4101", 50_000m, ClientProject)),
                out _, out var errors));
            Assert.Contains(errors, e => e.Contains("رقابي"));
            Assert.Contains(errors, e => e.Contains("اليدوي ممنوع"));
            Assert.Empty(ledger.Entries);
        }

        [Fact]
        public void SubledgerEntry_MatchingModule_Posts_WrongModuleOrNoDocument_Rejected()
        {
            var ledger = NewLedger();
            PostOk(ledger, GlJournalEntry.CreateFromSubledger(
                "S1", Jan10, "أتعاب آجلة", GlSubledgerModule.Customers,
                "INV-1",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 50_000m, ClientProject),
                    GlJournalLine.CreditLine("4101", 50_000m, ClientProject),
                }));
            Assert.Equal(50_000m, ledger.SignedBalance("1103"));

            // دفتر الموردين لا يمس رقابي العملاء.
            Assert.False(ledger.TryPost(GlJournalEntry.CreateFromSubledger(
                "S2", Jan10, "محاولة خاطئة", GlSubledgerModule.Suppliers,
                "PO-1",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 1_000m, ClientProject),
                    GlJournalLine.CreditLine("1101", 1_000m),
                }), out _, out var wrongModule));
            Assert.Contains(wrongModule, e => e.Contains("رقابي لدفتر آخر"));

            // بلا مرجع مستند مصدر مرفوض.
            Assert.False(ledger.TryPost(GlJournalEntry.CreateFromSubledger(
                "S3", Jan10, "بلا مستند", GlSubledgerModule.Customers, " ",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 1_000m, ClientProject),
                    GlJournalLine.CreditLine("4101", 1_000m, ClientProject),
                }), out _, out var noDocument));
            Assert.Contains(noDocument, e => e.Contains("مرجع مستند"));

            // مصرّح من دفتر ولا يمس رقابيّه: ادعاء مصدر مرفوض.
            Assert.False(ledger.TryPost(GlJournalEntry.CreateFromSubledger(
                "S4", Jan10, "ادعاء مصدر", GlSubledgerModule.Customers,
                "INV-2",
                new[]
                {
                    GlJournalLine.DebitLine("1101", 1_000m),
                    GlJournalLine.CreditLine("4101", 1_000m, ClientProject),
                }), out _, out var noControl));
            Assert.Contains(noControl, e => e.Contains("لا يمس أي حساب رقابي"));
        }

        // ---------- العكس المرتبط ----------

        private static GlLedger LedgerWithSubledgerEntry()
        {
            var ledger = NewLedger();
            PostOk(ledger, GlJournalEntry.CreateFromSubledger(
                "S1", Jan10, "أتعاب آجلة", GlSubledgerModule.Customers,
                "INV-1",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 50_000m, ClientProject),
                    GlJournalLine.CreditLine("4101", 50_000m, ClientProject),
                }));
            return ledger;
        }

        [Fact]
        public void Reversal_IsLinkedBothWays_MirrorsLines_AndNetsZero()
        {
            var ledger = LedgerWithSubledgerEntry();
            Assert.True(ledger.TryReverse("S1", "R1", Jan10.AddDays(2),
                "فاتورة ملغاة", out var reversal, out var errors),
                string.Join("؛ ", errors));

            Assert.Equal(GlEntrySource.Reversal, reversal!.Source);
            Assert.Equal("S1", reversal.ReversalOfEntryId);
            Assert.Equal(GlEntryStatus.Posted, reversal.Status);
            var original = ledger.Find("S1")!;
            Assert.Equal(GlEntryStatus.Reversed, original.Status);
            Assert.Equal("R1", original.ReversedByEntryId);

            // المرآة: نفس الحساب والأبعاد، والجانبان متبادلان.
            var mirrored = reversal.Lines.Single(l => l.AccountCode == "1103");
            Assert.Equal(0m, mirrored.Debit);
            Assert.Equal(50_000m, mirrored.Credit);
            Assert.Equal("C-09", mirrored.EffectiveDimensions.ClientRef);
            Assert.Equal("قطعة 141", mirrored.EffectiveDimensions.ProjectRef);

            // الرقابي صُفّر بالعكس المرتبط رغم منع اليدوي عليه.
            Assert.Equal(0m, ledger.SignedBalance("1103"));
            Assert.Equal(0m, ledger.SignedBalance("4101"));
            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
            Assert.Equal(2, ledger.Entries.Count);
        }

        [Fact]
        public void Reversal_RejectsDoubleUnknownReversalOfReversalEarlyDateAndNoReason()
        {
            var ledger = LedgerWithSubledgerEntry();

            Assert.False(ledger.TryReverse("NOPE", "R0", Jan10, "سبب",
                out _, out var unknown));
            Assert.Contains(unknown, e => e.Contains("غير مرحّل"));

            Assert.False(ledger.TryReverse("S1", "R0", Jan10.AddDays(-1),
                "سبب", out _, out var early));
            Assert.Contains(early, e => e.Contains("قبل تاريخ"));

            Assert.False(ledger.TryReverse("S1", "R0", Jan10, " ",
                out _, out var noReason));
            Assert.Contains(noReason, e => e.Contains("سببًا"));

            Assert.True(ledger.TryReverse("S1", "R1", Jan10, "إلغاء",
                out _, out _));

            Assert.False(ledger.TryReverse("S1", "R2", Jan10, "ثانية",
                out _, out var twice));
            Assert.Contains(twice, e => e.Contains("معكوس سلفًا"));

            Assert.False(ledger.TryReverse("R1", "R3", Jan10, "عكس العكس",
                out _, out var reversalOfReversal));
            Assert.Contains(reversalOfReversal, e => e.Contains("لا يُعكس العكس"));

            Assert.False(ledger.TryReverse("S1", "R1", Jan10, "رقم مكرر",
                out _, out var duplicateId));
            Assert.Contains(duplicateId, e => e.Contains("مستخدم من قبل"));

            // لا شيء تغيّر بالمحاولات المرفوضة.
            Assert.Equal(2, ledger.Entries.Count);
            Assert.Equal(0m, ledger.SignedBalance("1103"));
        }

        [Fact]
        public void ManualEntryReversal_AlsoNetsZero_AndBalanceAsOfRespectsDate()
        {
            var ledger = NewLedger();
            PostOk(ledger, Manual("E1",
                GlJournalLine.DebitLine("5102", 5_000m, Office),
                GlJournalLine.CreditLine("1101", 5_000m)));
            Assert.Equal(5_000m, ledger.SignedBalance("5102", Jan10));
            Assert.Equal(0m, ledger.SignedBalance("5102", Jan10.AddDays(-1)));

            Assert.True(ledger.TryReverse("E1", "R1", Jan10.AddDays(5),
                "إيجار سُجّل مرتين", out _, out _));
            Assert.Equal(5_000m, ledger.SignedBalance("5102", Jan10.AddDays(4)));
            Assert.Equal(0m, ledger.SignedBalance("5102"));
        }
    }
}
