using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 6 — توحيد تعريف الدخل بين التقارير: مصدر حساب واحد
    /// (FinancialSummaryService) بدخل موحّد وأسس مصروفات مسمّاة.
    /// بيانات اصطناعية فقط. السيناريو: حركة واحدة من كل نوع بمبلغ
    /// مميز، فتظهر مساهمة كل نوع في كل أساس بلا التباس، وتُقارن
    /// الأرقام بصيغ التعريفات القديمة (قبل التوحيد) رقمًا برقم —
    /// المطلوب صفر تغيير في أي رقم معروض.
    /// </summary>
    public class FinancialSummaryServiceTests
    {
        // مبلغ مميز لكل نوع (قوى الاثنين ×10) حتى يُعرف مصدر أي فرق
        private static readonly (TransactionType Type, decimal Amount)[] AllTypes =
        {
            (TransactionType.Income, 100m),
            (TransactionType.Deposit, 200m),
            (TransactionType.CustomerPayment, 400m),
            (TransactionType.Expense, 10m),
            (TransactionType.Withdrawal, 20m),
            (TransactionType.PaySupplier, 40m),
            (TransactionType.OfficeExpense, 80m),
            (TransactionType.CostOfPurchase, 160m),
            (TransactionType.PettyCash, 320m),
            (TransactionType.IssueCommitment, 640m),
            (TransactionType.Other, 1280m),
            (TransactionType.Transfer, 2560m),
            (TransactionType.TreasuryTransfer, 5120m),
        };

        private static IncomeExpenseTotals Totals(FinancialBasis basis) =>
            FinancialSummaryService.Summarize(AllTypes, basis, r => r.Type, r => r.Amount);

        [Fact]
        public void IncomeDefinition_IsOneSet_ForEveryBasis()
        {
            // وارد 100 + إيداع 200 + دفع عميل 400 = 700 على كل أساس
            foreach (var basis in Enum.GetValues<FinancialBasis>())
            {
                Assert.Equal(700m, Totals(basis).Income);
                Assert.Equal(3, Totals(basis).IncomeCount);
            }

            Assert.Equal(
                new[]
                {
                    TransactionType.Income,
                    TransactionType.Deposit,
                    TransactionType.CustomerPayment
                },
                FinancialSummaryService.IncomeTypes);
        }

        [Fact]
        public void ExpenseBases_AreNamedAndExact()
        {
            // تشغيلي: 10+20+40+80+160+320 = 630 (بلا إصدار التزام/أخرى)
            Assert.Equal(630m, Totals(FinancialBasis.Operating).Expense);
            Assert.Equal(70m, Totals(FinancialBasis.Operating).Net);

            // خزينة حسب النوع: 20+10+80+40+640 = 790
            // (إصدار التزام داخل، تكلفة مشتريات/صندوق عهدة خارج)
            Assert.Equal(790m, Totals(FinancialBasis.TreasuryByType).Expense);
            Assert.Equal(-90m, Totals(FinancialBasis.TreasuryByType).Net);

            // كشف مخصص شامل: 630 + إصدار التزام 640 + أخرى 1280 = 2550
            Assert.Equal(2550m, Totals(FinancialBasis.CustomStatement).Expense);
            Assert.Equal(-1850m, Totals(FinancialBasis.CustomStatement).Net);

            // التحويلات خارج الإيرادات والمصروفات على كل أساس
            foreach (var basis in Enum.GetValues<FinancialBasis>())
            {
                Assert.Equal(FinancialDirection.Outside,
                    FinancialSummaryService.DirectionOf(TransactionType.Transfer, basis));
                Assert.Equal(FinancialDirection.Outside,
                    FinancialSummaryService.DirectionOf(TransactionType.TreasuryTransfer, basis));
            }
        }

        [Fact]
        public void Classification_EveryTypeEveryBasis_MatchesLegacyDefinitions()
        {
            // صيغ ما قبل التوحيد كما كانت مكررة في الشاشات الأربع
            static bool LegacyIncome(TransactionType t) =>
                t is TransactionType.Income or TransactionType.Deposit
                    or TransactionType.CustomerPayment;
            static bool LegacyOperatingExpense(TransactionType t) =>
                t is TransactionType.Expense or TransactionType.Withdrawal
                    or TransactionType.PaySupplier or TransactionType.OfficeExpense
                    or TransactionType.CostOfPurchase or TransactionType.PettyCash;
            static bool LegacyTreasuryExpense(TransactionType t) =>
                t is TransactionType.Withdrawal or TransactionType.Expense
                    or TransactionType.OfficeExpense or TransactionType.PaySupplier
                    or TransactionType.IssueCommitment;
            static bool LegacyCustomExpense(TransactionType t) =>
                t is TransactionType.Expense or TransactionType.Withdrawal
                    or TransactionType.OfficeExpense or TransactionType.PaySupplier
                    or TransactionType.IssueCommitment or TransactionType.CostOfPurchase
                    or TransactionType.PettyCash or TransactionType.Other;

            foreach (var type in Enum.GetValues<TransactionType>())
            {
                Assert.Equal(LegacyIncome(type), FinancialSummaryService.IsIncomeType(type));
                Assert.Equal(LegacyOperatingExpense(type),
                    FinancialSummaryService.IsExpenseType(type, FinancialBasis.Operating));
                Assert.Equal(LegacyTreasuryExpense(type),
                    FinancialSummaryService.IsExpenseType(type, FinancialBasis.TreasuryByType));
                Assert.Equal(LegacyCustomExpense(type),
                    FinancialSummaryService.IsExpenseType(type, FinancialBasis.CustomStatement));

                // واجهات البناة العامة تفوّض للمصدر نفسه
                Assert.Equal(LegacyIncome(type), AdvancedReportsReportBuilder.IsIncomeType(type));
                Assert.Equal(LegacyOperatingExpense(type), AdvancedReportsReportBuilder.IsExpenseType(type));
                Assert.Equal(LegacyIncome(type), TreasuryExportBuilder.IsIncomeType(type));
                Assert.Equal(LegacyTreasuryExpense(type), TreasuryExportBuilder.IsExpenseType(type));
                Assert.Equal(LegacyIncome(type), CustomReportExportBuilder.IsIncomeType(type));
                Assert.Equal(LegacyCustomExpense(type), CustomReportExportBuilder.IsExpenseType(type));
            }
        }

        [Fact]
        public void NarrowDefinitions_StayNarrowAndNamed()
        {
            // إيراد عميل: وارد + دفع عميل = 500 (الإيداع 200 خارج)
            Assert.Equal(500m, AllTypes
                .Where(r => FinancialSummaryService.IsClientRevenueType(r.Type))
                .Sum(r => r.Amount));

            // تحليل الأداء: وارد فقط 100 مقابل مصروف + تكلفة مشتريات 170
            Assert.Equal(100m, AllTypes
                .Where(r => FinancialSummaryService.IsPerformanceIncomeType(r.Type))
                .Sum(r => r.Amount));
            Assert.Equal(170m, AllTypes
                .Where(r => FinancialSummaryService.IsPerformanceExpenseType(r.Type))
                .Sum(r => r.Amount));
        }

        [Fact]
        public void Builders_AllReadTheUnifiedSource_SameScenarioSameNumbers()
        {
            var day = new DateTime(2026, 1, 15);

            // التقارير المتقدمة: البطاقات (خزينة) والشهري (معاملات) — أساس تشغيلي
            var analytics = AdvancedReportsReportBuilder.Compute(new AdvancedReportsSnapshot
            {
                FromDate = new DateTime(2026, 1, 1),
                ToDate = new DateTime(2026, 1, 31),
                TreasuryRows = AllTypes.Select(r => new AdvancedTreasuryRow
                    { Date = day, Type = r.Type, Amount = r.Amount }).ToList(),
                TransactionRows = AllTypes.Select(r => new AdvancedTransactionRow
                    { Date = day, Type = r.Type, Amount = r.Amount }).ToList(),
            });
            Assert.Equal(700m, analytics.SummaryIncome);
            Assert.Equal(630m, analytics.SummaryExpense);
            Assert.Equal(700m, analytics.Monthly.Sum(m => m.Income));
            Assert.Equal(630m, analytics.Monthly.Sum(m => m.Expense));

            // لوحة التحكم: معاملات، أساس تشغيلي — نفس الرقمين
            var dashboard = DashboardReportBuilder.Compute(
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31),
                AllTypes.Select(r => new Transaction
                {
                    Date = day, Type = r.Type, Amount = r.Amount,
                    ClientId = FinancialSummaryService.IsIncomeType(r.Type) ? 1 : null
                }).ToList(),
                previousIncome: 0, previousExpense: 0,
                clientNames: new Dictionary<int, string> { [1] = "عميل تجريبي" },
                unpaidIncomeTransactions: new List<Transaction>(),
                treasuryBalance: 0, lastMonthExpenses: 0);
            Assert.Equal(700m, dashboard.TotalIncome);
            Assert.Equal(630m, dashboard.TotalExpense);
            // أعلى العملاء بإيراد العميل الضيق: 500 بلا الإيداع
            Assert.Equal(500m, dashboard.TopClients.Single().Amount);

            // التقرير المخصص: كشف شامل — الفرق مسمّى بمبلغيه
            var custom = CustomReportExportBuilder.Compute(
                AllTypes.Select((r, i) => new TreasuryTransaction
                {
                    Id = i + 1, Date = day, Type = r.Type, Amount = r.Amount,
                    FromAccount = "كاش", ToAccount = "جهة تجريبية"
                }).ToList(),
                new CustomReportFilters
                {
                    FromDate = new DateTime(2026, 1, 1),
                    ToDate = new DateTime(2026, 1, 31)
                });
            Assert.Equal(700m, custom.TotalIncome);
            Assert.Equal(2550m, custom.TotalExpense);
            Assert.Equal(640m, custom.IssueCommitmentTotal);
            Assert.Equal(1280m, custom.OtherTotal);
            Assert.Equal(7680m, custom.TotalTransfers);
        }

        [Fact]
        public void TreasurySummary_RewiredToUnifiedSource_SameNumbers()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            using var context = new AppDbContext(options);
            var today = DateTime.Today;
            foreach (var (type, amount) in AllTypes)
            {
                context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Date = today, Type = type, Amount = amount,
                    FromAccount = "جهة تجريبية", ToAccount = "كاش"
                });
            }
            context.SaveChanges();

            var summary = FinancialSummaryService.GetTreasuryBasedSummary(context);

            // أساس الخزينة حسب النوع — نفس أرقام ما قبل التوحيد
            Assert.Equal(700m, summary.TotalIncome);
            Assert.Equal(790m, summary.TotalExpenses);
            Assert.Equal(700m, summary.TodayIncome);
            Assert.Equal(790m, summary.TodayExpense);
            Assert.Equal(3, summary.TodayIncomeCount);
            Assert.Equal(5, summary.TodayExpenseCount);
        }
    }
}
