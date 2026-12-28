using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.DoubleEntry;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أساس قيد مزدوج نقي معزول: شجرة حسابات،
    /// قيد متوازن مدين=دائن، دفتر أستاذ، ميزان مراجعة، قائمة دخل،
    /// مركز مالي، قيد عكسي وقيد إقفال. بلا قاعدة بيانات ولا بيانات حية.
    /// </summary>
    public class DoubleEntryFoundationTests
    {
        private static readonly ChartOfAccounts Chart =
            ChartOfAccounts.DefaultEgyptianOfficeChart();
        private static readonly DateTime Jan1 = new(2026, 1, 1);

        private static JournalEntry Posted(
            string id, DateTime date, string description,
            params JournalLine[] lines)
        {
            var draft = new JournalEntry(id, date, description, lines);
            Assert.True(JournalEntryLogic.TryPost(draft, Chart,
                out var posted, out var errors),
                string.Join("؛ ", errors));
            return posted!;
        }

        /// <summary>سيناريو مكتب كامل بأرقام محسوبة يدويًا في التعليقات.</summary>
        private static List<JournalEntry> OfficeScenario() => new()
        {
            // افتتاحي: خزينة 100,000 مقابل رأس مال
            Posted("E1", Jan1, "رأس المال الافتتاحي",
                JournalLine.DebitLine("1101", 100_000m),
                JournalLine.CreditLine("3101", 100_000m)),
            // أتعاب ترخيص آجلة 50,000
            Posted("E2", Jan1.AddDays(9), "أتعاب ترخيص",
                JournalLine.DebitLine("1103", 50_000m, projectRef: "قطعة 141"),
                JournalLine.CreditLine("4101", 50_000m, projectRef: "قطعة 141")),
            // تحصيل 30,000 من العملاء
            Posted("E3", Jan1.AddDays(14), "تحصيل من عميل",
                JournalLine.DebitLine("1101", 30_000m),
                JournalLine.CreditLine("1103", 30_000m)),
            // دفعة مقدمة من عميل 20,000 — التزام لا إيراد
            Posted("E4", Jan1.AddDays(15), "دفعة مقدمة",
                JournalLine.DebitLine("1101", 20_000m),
                JournalLine.CreditLine("2102", 20_000m)),
            // رواتب 12,000 وإيجار 5,000 نقدًا
            Posted("E5", Jan1.AddDays(29), "رواتب يناير",
                JournalLine.DebitLine("5101", 12_000m),
                JournalLine.CreditLine("1101", 12_000m)),
            Posted("E6", Jan1.AddDays(29), "إيجار المكتب",
                JournalLine.DebitLine("5102", 5_000m),
                JournalLine.CreditLine("1101", 5_000m)),
            // إهلاك 1,000 مقابل مجمع الإهلاك (حساب مقابل)
            Posted("E7", Jan1.AddDays(30), "إهلاك شهري",
                JournalLine.DebitLine("5106", 1_000m),
                JournalLine.CreditLine("1202", 1_000m)),
            // مسحوبات شريك 3,000
            Posted("E8", Jan1.AddDays(30), "مسحوبات",
                JournalLine.DebitLine("3103", 3_000m),
                JournalLine.CreditLine("1101", 3_000m)),
        };

        // ---------- شجرة الحسابات ----------

        [Fact]
        public void DefaultChart_IsValid_WithEgyptianOfficeAccounts()
        {
            Assert.NotNull(Chart.Find("1101")); // الخزينة
            Assert.NotNull(Chart.Find("2106")); // ضريبة قيمة مضافة مستحقة
            Assert.NotNull(Chart.Find("2107")); // خصم من المنبع
            Assert.False(Chart.Find("1")!.IsPostable);
            Assert.True(Chart.Find("1101")!.IsPostable);
            Assert.Equal(3, Chart.LevelOf("1101"));
            Assert.Equal(1, Chart.LevelOf("1"));
        }

        [Fact]
        public void NormalSide_FollowsType_AndContraFlips()
        {
            Assert.Equal(BalanceSide.Debit, Chart.Find("1101")!.NormalSide);
            Assert.Equal(BalanceSide.Credit, Chart.Find("2101")!.NormalSide);
            Assert.Equal(BalanceSide.Credit, Chart.Find("3101")!.NormalSide);
            Assert.Equal(BalanceSide.Credit, Chart.Find("4101")!.NormalSide);
            Assert.Equal(BalanceSide.Debit, Chart.Find("5101")!.NormalSide);
            // مقابل: مجمع إهلاك دائن رغم أنه أصول، ومسحوبات مدينة رغم أنها حقوق ملكية
            Assert.Equal(BalanceSide.Credit, Chart.Find("1202")!.NormalSide);
            Assert.Equal(BalanceSide.Debit, Chart.Find("3103")!.NormalSide);
        }

        [Fact]
        public void Chart_Rollup_IncludesDescendants()
        {
            var codes = Chart.SelfAndDescendants("11").Select(a => a.Code).ToList();
            Assert.Contains("1101", codes);
            Assert.Contains("1107", codes);
            Assert.DoesNotContain("1201", codes);
        }

        [Fact]
        public void TryCreate_RejectsBrokenCharts()
        {
            // كود مكرر
            Assert.False(ChartOfAccounts.TryCreate(new[]
            {
                new Account("1", "أ", AccountType.Asset, null, false),
                new Account("1", "ب", AccountType.Asset, null, false),
            }, out var chart, out var errors));
            Assert.Null(chart);
            Assert.Contains(errors, e => e.Contains("مكرر"));

            // أب غير موجود
            Assert.False(ChartOfAccounts.TryCreate(new[]
            {
                new Account("1101", "خزينة", AccountType.Asset, "99"),
            }, out _, out errors));
            Assert.Contains(errors, e => e.Contains("غير موجود"));

            // أب قابل للترحيل وله ابن + ابن من نوع مختلف
            Assert.False(ChartOfAccounts.TryCreate(new[]
            {
                new Account("1", "أصول", AccountType.Asset),
                new Account("1101", "إيراد", AccountType.Revenue, "1"),
            }, out _, out errors));
            Assert.Contains(errors, e => e.Contains("تجميعي"));
            Assert.Contains(errors, e => e.Contains("نوع مختلف"));

            // دورة
            Assert.False(ChartOfAccounts.TryCreate(new[]
            {
                new Account("1", "أ", AccountType.Asset, "2", false),
                new Account("2", "ب", AccountType.Asset, "1", false),
            }, out _, out errors));
            Assert.Contains(errors, e => e.Contains("دورة"));
        }

        // ---------- التحقق من القيد ----------

        [Fact]
        public void Validate_RejectsUnbalancedEntry_WithExactDifference()
        {
            var entry = new JournalEntry("X1", Jan1, "غير متوازن", new[]
            {
                JournalLine.DebitLine("1101", 1_000m),
                JournalLine.CreditLine("4101", 999.99m),
            });
            var errors = JournalEntryLogic.Validate(entry, Chart);
            Assert.Contains(errors, e => e.Contains("غير متوازن") && e.Contains("0.01"));
            Assert.False(entry.IsBalanced);
        }

        [Theory]
        [InlineData("single")]
        [InlineData("both-sides")]
        [InlineData("zero")]
        [InlineData("negative")]
        [InlineData("three-decimals")]
        [InlineData("unknown-account")]
        [InlineData("group-account")]
        [InlineData("no-description")]
        public void Validate_RejectsMalformedEntries(string kind)
        {
            var entry = kind switch
            {
                "single" => new JournalEntry("X", Jan1, "بيان",
                    new[] { JournalLine.DebitLine("1101", 100m) }),
                "both-sides" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        new JournalLine("1101", 100m, 100m),
                        JournalLine.CreditLine("4101", 0m),
                    }),
                "zero" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        JournalLine.DebitLine("1101", 0m),
                        JournalLine.CreditLine("4101", 0m),
                    }),
                "negative" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        JournalLine.DebitLine("1101", -100m),
                        JournalLine.CreditLine("4101", -100m),
                    }),
                "three-decimals" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        JournalLine.DebitLine("1101", 100.001m),
                        JournalLine.CreditLine("4101", 100.001m),
                    }),
                "unknown-account" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        JournalLine.DebitLine("9999", 100m),
                        JournalLine.CreditLine("4101", 100m),
                    }),
                "group-account" => new JournalEntry("X", Jan1, "بيان",
                    new[]
                    {
                        JournalLine.DebitLine("11", 100m),
                        JournalLine.CreditLine("4101", 100m),
                    }),
                _ => new JournalEntry("X", Jan1, "  ",
                    new[]
                    {
                        JournalLine.DebitLine("1101", 100m),
                        JournalLine.CreditLine("4101", 100m),
                    }),
            };
            Assert.NotEmpty(JournalEntryLogic.Validate(entry, Chart));
            Assert.False(JournalEntryLogic.TryPost(entry, Chart, out _, out _));
        }

        [Fact]
        public void Validate_RejectsInactiveAccount()
        {
            Assert.True(ChartOfAccounts.TryCreate(new[]
            {
                new Account("1", "أصول", AccountType.Asset, null, false),
                new Account("1101", "خزينة", AccountType.Asset, "1",
                    IsActive: false),
                new Account("4", "إيرادات", AccountType.Revenue, null, false),
                new Account("4101", "أتعاب", AccountType.Revenue, "4"),
            }, out var chart, out _));
            var entry = new JournalEntry("X", Jan1, "بيان", new[]
            {
                JournalLine.DebitLine("1101", 100m),
                JournalLine.CreditLine("4101", 100m),
            });
            Assert.Contains(JournalEntryLogic.Validate(entry, chart!),
                e => e.Contains("موقوف"));
        }

        [Fact]
        public void MultiLineVatEntry_Balances()
        {
            // فاتورة 10,000 + ضريبة قيمة مضافة 14% = 11,400 على العميل
            var entry = Posted("V1", Jan1, "فاتورة أتعاب بضريبة", 
                JournalLine.DebitLine("1103", 11_400m),
                JournalLine.CreditLine("4101", 10_000m),
                JournalLine.CreditLine("2106", 1_400m));
            Assert.True(entry.IsBalanced);
            Assert.Equal(11_400m, entry.TotalDebit);
        }

        // ---------- الترحيل والعكس ----------

        [Fact]
        public void Post_DoesNotMutateDraft_AndCannotPostTwice()
        {
            var draft = new JournalEntry("P1", Jan1, "بيان", new[]
            {
                JournalLine.DebitLine("1101", 500m),
                JournalLine.CreditLine("4101", 500m),
            });
            Assert.True(JournalEntryLogic.TryPost(draft, Chart, out var posted, out _));
            Assert.Equal(JournalEntryStatus.Draft, draft.Status);
            Assert.Equal(JournalEntryStatus.Posted, posted!.Status);
            Assert.False(JournalEntryLogic.TryPost(posted, Chart, out _, out _));
        }

        [Fact]
        public void Reversal_MirrorsEntry_AndNetsToZeroInLedger()
        {
            var original = Posted("R1", Jan1, "مصروف بالخطأ",
                JournalLine.DebitLine("5107", 2_000m),
                JournalLine.CreditLine("1101", 2_000m));
            Assert.True(JournalEntryLogic.TryReverse(
                original, Chart, "R1-REV", Jan1.AddDays(1), "تسجيل مكرر",
                out var reversed, out var reversal, out var errors),
                string.Join("؛ ", errors));

            Assert.Equal(JournalEntryStatus.Reversed, reversed!.Status);
            Assert.Equal("R1-REV", reversed.ReversedByEntryId);
            Assert.Equal(JournalEntryStatus.Posted, reversal!.Status);
            Assert.Equal("R1", reversal.ReversesEntryId);
            Assert.Equal(2_000m, reversal.Lines
                .Single(l => l.AccountCode == "1101").Debit);

            var ledger = GeneralLedgerLogic.BuildLedger(
                Chart, new[] { reversed, reversal }, "1101", Jan1, Jan1.AddDays(31));
            Assert.Equal(0m, ledger.ClosingBalance);
            Assert.Equal(2, ledger.Lines.Count); // الأصل والعكسي ظاهران معًا
        }

        [Fact]
        public void Reversal_RejectsDraft_DoubleReversal_AndReversingAReversal()
        {
            var draft = new JournalEntry("D1", Jan1, "مسودة", new[]
            {
                JournalLine.DebitLine("1101", 100m),
                JournalLine.CreditLine("4101", 100m),
            });
            Assert.False(JournalEntryLogic.TryReverse(draft, Chart,
                "D1-REV", Jan1, null, out _, out _, out _));

            var posted = Posted("D2", Jan1, "مرحّل",
                JournalLine.DebitLine("1101", 100m),
                JournalLine.CreditLine("4101", 100m));
            Assert.True(JournalEntryLogic.TryReverse(posted, Chart,
                "D2-REV", Jan1, null, out var reversed, out var reversal, out _));
            Assert.False(JournalEntryLogic.TryReverse(reversed!, Chart,
                "D2-REV2", Jan1, null, out _, out _, out _));
            Assert.False(JournalEntryLogic.TryReverse(reversal!, Chart,
                "D2-REV3", Jan1, null, out _, out _, out _));
        }

        // ---------- دفتر الأستاذ ----------

        [Fact]
        public void Ledger_Cash_RunningBalanceAndClosing()
        {
            // خزينة: +100,000 +30,000 +20,000 −12,000 −5,000 −3,000 = 130,000 مدين
            var ledger = GeneralLedgerLogic.BuildLedger(
                Chart, OfficeScenario(), "1101", Jan1, Jan1.AddDays(31));
            Assert.Equal(0m, ledger.OpeningBalance);
            Assert.Equal(150_000m, ledger.TotalDebit);
            Assert.Equal(20_000m, ledger.TotalCredit);
            Assert.Equal(130_000m, ledger.ClosingBalance);
            Assert.Equal(130_000m, ledger.ClosingInNormalSide);
            Assert.False(ledger.HasAbnormalBalance);
            Assert.Equal(100_000m, ledger.Lines[0].RunningBalance);
        }

        [Fact]
        public void Ledger_OpeningBalance_IsEverythingBeforePeriod()
        {
            var ledger = GeneralLedgerLogic.BuildLedger(
                Chart, OfficeScenario(), "1101",
                Jan1.AddDays(15), Jan1.AddDays(31));
            // قبل 16 يناير: 100,000 + 30,000 = 130,000
            Assert.Equal(130_000m, ledger.OpeningBalance);
            Assert.Equal(130_000m, ledger.ClosingBalance);
        }

        [Fact]
        public void Ledger_GroupAccount_RollsUpDescendants_AndKeepsProjectRef()
        {
            var entries = OfficeScenario();
            var currentAssets = GeneralLedgerLogic.BuildLedger(
                Chart, entries, "11", Jan1, Jan1.AddDays(31));
            // أصول متداولة: خزينة 130,000 + عملاء 20,000 = 150,000
            Assert.Equal(150_000m, currentAssets.ClosingBalance);

            var clients = GeneralLedgerLogic.BuildLedger(
                Chart, entries, "1103", Jan1, Jan1.AddDays(31));
            Assert.Equal("قطعة 141", clients.Lines[0].ProjectRef);
            Assert.Equal(20_000m, clients.ClosingBalance);
        }

        [Fact]
        public void Ledger_FlagsAbnormalBalance()
        {
            var entries = new[]
            {
                Posted("A1", Jan1, "صرف بلا رصيد",
                    JournalLine.DebitLine("5107", 700m),
                    JournalLine.CreditLine("1101", 700m)),
            };
            var cash = GeneralLedgerLogic.BuildLedger(
                Chart, entries, "1101", Jan1, Jan1.AddDays(31));
            Assert.Equal(-700m, cash.ClosingBalance);
            Assert.True(cash.HasAbnormalBalance);
        }

        [Fact]
        public void Drafts_NeverEnterLedgerOrStatements()
        {
            var entries = OfficeScenario();
            entries.Add(new JournalEntry("DRAFT", Jan1, "مسودة ضخمة", new[]
            {
                JournalLine.DebitLine("1101", 999_999m),
                JournalLine.CreditLine("4101", 999_999m),
            }));
            var cash = GeneralLedgerLogic.BuildLedger(
                Chart, entries, "1101", Jan1, Jan1.AddDays(31));
            Assert.Equal(130_000m, cash.ClosingBalance);
        }

        // ---------- ميزان المراجعة ----------

        [Fact]
        public void TrialBalance_Balances_AndRespectsAsOf()
        {
            var entries = OfficeScenario();
            var tb = GeneralLedgerLogic.BuildTrialBalance(
                Chart, entries, Jan1.AddDays(31));
            Assert.True(tb.IsBalanced);
            Assert.Equal(0m, tb.Difference);
            // مدين: خزينة 130k + عملاء 20k + مسحوبات 3k + مصروفات 18k = 171k
            Assert.Equal(171_000m, tb.TotalDebitBalances);
            // دائن: مجمع إهلاك 1k + دفعات مقدمة 20k + رأس مال 100k + إيراد 50k
            Assert.Equal(171_000m, tb.TotalCreditBalances);

            var early = GeneralLedgerLogic.BuildTrialBalance(Chart, entries, Jan1);
            Assert.True(early.IsBalanced);
            Assert.Equal(100_000m, early.TotalDebitBalances);
        }

        // ---------- القوائم المالية ----------

        [Fact]
        public void IncomeStatement_AdvanceIsNotRevenue()
        {
            var income = FinancialStatementsLogic.BuildIncomeStatement(
                Chart, OfficeScenario(), Jan1, Jan1.AddDays(31));
            Assert.Equal(50_000m, income.TotalRevenue); // الدفعة المقدمة خارجها
            Assert.Equal(18_000m, income.TotalExpense); // 12k + 5k + إهلاك 1k
            Assert.Equal(32_000m, income.NetProfit);
            Assert.True(income.IsProfit);
        }

        [Fact]
        public void BalanceSheet_Balances_WithContraAndDrawings()
        {
            var sheet = FinancialStatementsLogic.BuildBalanceSheet(
                Chart, OfficeScenario(), Jan1.AddDays(31));
            // أصول: خزينة 130k + عملاء 20k − مجمع إهلاك 1k = 149k
            Assert.Equal(149_000m, sheet.TotalAssets);
            Assert.Equal(20_000m, sheet.TotalLiabilities);
            // حقوق ملكية: رأس مال 100k − مسحوبات 3k = 97k
            Assert.Equal(97_000m, sheet.TotalEquity);
            Assert.Equal(32_000m, sheet.UnclosedPeriodResult);
            Assert.True(sheet.IsBalanced);
        }

        [Fact]
        public void ClosingEntry_MovesProfitToRetainedEarnings_AndSheetStillBalances()
        {
            var entries = OfficeScenario();
            Assert.True(FinancialStatementsLogic.TryBuildClosingEntry(
                Chart, entries, "CLOSE-2026-01", Jan1.AddDays(31), "3102",
                out var closingDraft, out var errors),
                string.Join("؛ ", errors));
            Assert.True(closingDraft!.IsBalanced);
            Assert.Equal(JournalEntryStatus.Draft, closingDraft.Status);

            Assert.True(JournalEntryLogic.TryPost(
                closingDraft, Chart, out var closing, out _));
            entries.Add(closing!);

            var incomeAfter = FinancialStatementsLogic.BuildIncomeStatement(
                Chart, entries, Jan1, Jan1.AddDays(31));
            Assert.Equal(0m, incomeAfter.NetProfit);

            var sheet = FinancialStatementsLogic.BuildBalanceSheet(
                Chart, entries, Jan1.AddDays(31));
            Assert.Equal(0m, sheet.UnclosedPeriodResult);
            // حقوق الملكية بعد الإقفال: 97k + ربح مرحّل 32k = 129k
            Assert.Equal(129_000m, sheet.TotalEquity);
            Assert.True(sheet.IsBalanced);
            Assert.True(GeneralLedgerLogic
                .BuildTrialBalance(Chart, entries, Jan1.AddDays(31)).IsBalanced);
        }

        [Fact]
        public void ClosingEntry_RejectsBadRetainedAccount_AndEmptyPeriod()
        {
            Assert.False(FinancialStatementsLogic.TryBuildClosingEntry(
                Chart, OfficeScenario(), "C1", Jan1.AddDays(31), "1101",
                out _, out var errors));
            Assert.Contains(errors, e => e.Contains("الأرباح المرحّلة"));

            Assert.False(FinancialStatementsLogic.TryBuildClosingEntry(
                Chart, Array.Empty<JournalEntry>(), "C2", Jan1, "3102",
                out _, out errors));
            Assert.Contains(errors, e => e.Contains("لا توجد"));
        }

        [Fact]
        public void LossPeriod_ClosesAsDebitToRetainedEarnings()
        {
            var entries = new List<JournalEntry>
            {
                Posted("L1", Jan1, "رأس مال",
                    JournalLine.DebitLine("1101", 10_000m),
                    JournalLine.CreditLine("3101", 10_000m)),
                Posted("L2", Jan1.AddDays(5), "مصروف بلا إيراد",
                    JournalLine.DebitLine("5102", 4_000m),
                    JournalLine.CreditLine("1101", 4_000m)),
            };
            var income = FinancialStatementsLogic.BuildIncomeStatement(
                Chart, entries, Jan1, Jan1.AddDays(31));
            Assert.Equal(-4_000m, income.NetProfit);
            Assert.False(income.IsProfit);

            Assert.True(FinancialStatementsLogic.TryBuildClosingEntry(
                Chart, entries, "CLOSE-L", Jan1.AddDays(31), "3102",
                out var closing, out _));
            Assert.Equal(4_000m, closing!.Lines
                .Single(l => l.AccountCode == "3102").Debit);
        }
    }
}
