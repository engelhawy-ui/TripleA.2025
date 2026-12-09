// FinancialSummaryService.cs
// [W5 — Phase 3] Centralized financial-summary computations.
//
// IMPORTANT (audit FULL-AUDIT.md §6.3 R2): the existing screens do NOT share
// one definition of "income / expense". Each method below replicates ONE
// existing screen's computation EXACTLY (same tables, same TransactionType
// sets, same date handling) so that centralizing the code never changes any
// number on any screen. Do NOT "unify" these definitions without a parity
// check against the screens that consume them.
//
// Definitions in use today:
//  A) Advanced overview  — AdvancedReportsWindow.LoadSummaryData:
//     TreasuryTransactions in [fromDate, toDate] + PurchaseInvoices totals
//     added to expenses.
//  B) Advanced monthly financial analysis — AdvancedReportsWindow.LoadMonthlyAnalysis:
//     Transactions grouped by month + PurchaseInvoices merged into each month.
//  C) Treasury summary cards — TreasuryReportsPage.LoadSummaryData:
//     TreasuryTransactions, ALL-TIME totals (no date range) + today's figures.
//     Note its expense type-set differs from A/B: it includes IssueCommitment
//     and excludes CostOfPurchase / PettyCash. Preserved as-is.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>Result of a period income/expense summary (definitions A/B).</summary>
    public class FinancialSummary
    {
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal NetProfit => TotalIncome - TotalExpense;
        public int TransactionCount { get; set; }

        /// <summary>Purchase-invoice total already included inside TotalExpense (definition A).</summary>
        public decimal PurchaseInvoicesTotal { get; set; }
    }

    /// <summary>One month of definition B (transactions-based monthly analysis).</summary>
    public class MonthlyFinancialSummary
    {
        public string Month { get; set; } = string.Empty; // "yyyy/MM"
        public int Year { get; set; }
        public int MonthNumber { get; set; }
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
        public double ProfitPercentage { get; set; }
        public int TransactionCount { get; set; }
    }

    /// <summary>Result of definition C (treasury-based summary cards).</summary>
    public class TreasurySummary
    {
        public decimal TotalIncome { get; set; }
        public decimal TotalExpenses { get; set; }
        public decimal CurrentBalance => TotalIncome - TotalExpenses;
        public decimal TodayIncome { get; set; }
        public decimal TodayExpense { get; set; }
        public decimal NetToday => TodayIncome - TodayExpense;
        public int TodayIncomeCount { get; set; }
        public int TodayExpenseCount { get; set; }
    }

    public static class FinancialSummaryService
    {
        // Income type-set shared by definitions A, B and C (identical in all three screens).
        private static bool IsIncomeType(TransactionType type) =>
            type == TransactionType.Income ||
            type == TransactionType.Deposit ||
            type == TransactionType.CustomerPayment;

        // Expense type-set of definitions A and B (AdvancedReportsWindow).
        private static bool IsAdvancedExpenseType(TransactionType type) =>
            type == TransactionType.Expense ||
            type == TransactionType.Withdrawal ||
            type == TransactionType.PaySupplier ||
            type == TransactionType.OfficeExpense ||
            type == TransactionType.CostOfPurchase ||
            type == TransactionType.PettyCash;

        // Expense type-set of definition C (TreasuryReportsPage) — DIFFERENT on
        // purpose: includes IssueCommitment, excludes CostOfPurchase/PettyCash.
        private static bool IsTreasuryExpenseType(TransactionType type) =>
            type == TransactionType.Withdrawal ||
            type == TransactionType.Expense ||
            type == TransactionType.OfficeExpense ||
            type == TransactionType.PaySupplier ||
            type == TransactionType.IssueCommitment;

        /// <summary>
        /// Definition A — replicates AdvancedReportsWindow.LoadSummaryData exactly:
        /// TreasuryTransactions with Date in [fromDate, toDate]; income = Income/
        /// Deposit/CustomerPayment; expense = Expense/Withdrawal/PaySupplier/
        /// OfficeExpense/CostOfPurchase/PettyCash PLUS SUM(PurchaseInvoices.TotalAmount)
        /// with InvoiceDate in the same range. Count = treasury rows + invoice rows.
        /// </summary>
        public static FinancialSummary GetAdvancedOverviewSummary(AppDbContext context, DateTime fromDate, DateTime toDate)
        {
            var transactions = context.TreasuryTransactions
                .Where(t => t.Date >= fromDate && t.Date <= toDate)
                .ToList();

            var totalIncome = transactions
                .Where(t => IsIncomeType(t.Type))
                .Sum(t => t.Amount);

            var totalExpense = transactions
                .Where(t => IsAdvancedExpenseType(t.Type))
                .Sum(t => t.Amount);

            var purchaseInvoicesTotal = context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                .Sum(pi => pi.TotalAmount);

            totalExpense += purchaseInvoicesTotal;

            var totalTransactions = transactions.Count + context.PurchaseInvoices
                .Count(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate);

            return new FinancialSummary
            {
                TotalIncome = totalIncome,
                TotalExpense = totalExpense,
                TransactionCount = totalTransactions,
                PurchaseInvoicesTotal = purchaseInvoicesTotal
            };
        }

        /// <summary>
        /// Definition B — replicates AdvancedReportsWindow.LoadMonthlyAnalysis exactly:
        /// Transactions grouped by (Year, Month) with the Advanced income/expense
        /// type-sets, then PurchaseInvoices grouped the same way are merged in
        /// (amount added to Expense, count added to TransactionCount), then
        /// NetProfit and ProfitPercentage are computed per month.
        /// </summary>
        public static List<MonthlyFinancialSummary> GetTransactionsBasedMonthlySummary(AppDbContext context, DateTime fromDate, DateTime toDate)
        {
            var monthlyData = context.Transactions
                .Where(t => t.Date >= fromDate && t.Date <= toDate)
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .Select(g => new MonthlyFinancialSummary
                {
                    Month = $"{g.Key.Year}/{g.Key.Month:D2}",
                    Year = g.Key.Year,
                    MonthNumber = g.Key.Month,
                    Income = g.Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Deposit || t.Type == TransactionType.CustomerPayment).Sum(t => t.Amount),
                    Expense = g.Where(t =>
                        t.Type == TransactionType.Expense ||
                        t.Type == TransactionType.Withdrawal ||
                        t.Type == TransactionType.PaySupplier ||
                        t.Type == TransactionType.OfficeExpense ||
                        t.Type == TransactionType.CostOfPurchase ||
                        t.Type == TransactionType.PettyCash).Sum(t => t.Amount),
                    TransactionCount = g.Count()
                })
                .OrderBy(x => x.Year)
                .ThenBy(x => x.MonthNumber)
                .ToList();

            var monthlyPurchaseInvoices = context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                .GroupBy(pi => new { pi.InvoiceDate.Year, pi.InvoiceDate.Month })
                .Select(g => new
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Amount = g.Sum(pi => pi.TotalAmount),
                    Count = g.Count()
                })
                .ToList();

            foreach (var monthData in monthlyData)
            {
                var purchaseData = monthlyPurchaseInvoices
                    .FirstOrDefault(pi => pi.Year == monthData.Year && pi.Month == monthData.MonthNumber);
                if (purchaseData != null)
                {
                    monthData.Expense += purchaseData.Amount;
                    monthData.TransactionCount += purchaseData.Count;
                }
            }

            foreach (var item in monthlyData)
            {
                item.NetProfit = item.Income - item.Expense;
                item.ProfitPercentage = item.Income > 0 ? (double)(item.NetProfit / item.Income) * 100 : 0;
            }

            return monthlyData;
        }

        /// <summary>
        /// Definition C — replicates TreasuryReportsPage.LoadSummaryData exactly:
        /// ALL TreasuryTransactions (no date filter) for the all-time totals and
        /// balance, plus today's rows (Date.Date == today) for the daily figures
        /// and counts, using the treasury expense type-set (with IssueCommitment).
        /// </summary>
        public static TreasurySummary GetTreasuryBasedSummary(AppDbContext context)
        {
            var today = DateTime.Today;

            var allTreasuryTransactions = context.TreasuryTransactions.ToList();

            var totalIncome = allTreasuryTransactions
                .Where(t => IsIncomeType(t.Type))
                .Sum(t => t.Amount);

            var totalExpenses = allTreasuryTransactions
                .Where(t => IsTreasuryExpenseType(t.Type))
                .Sum(t => t.Amount);

            var todayTreasuryTransactions = allTreasuryTransactions
                .Where(t => t.Date.Date == today)
                .ToList();

            var todayIncome = todayTreasuryTransactions
                .Where(t => IsIncomeType(t.Type))
                .Sum(t => t.Amount);

            var todayExpense = todayTreasuryTransactions
                .Where(t => IsTreasuryExpenseType(t.Type))
                .Sum(t => t.Amount);

            return new TreasurySummary
            {
                TotalIncome = totalIncome,
                TotalExpenses = totalExpenses,
                TodayIncome = todayIncome,
                TodayExpense = todayExpense,
                TodayIncomeCount = todayTreasuryTransactions.Count(t => IsIncomeType(t.Type)),
                TodayExpenseCount = todayTreasuryTransactions.Count(t => IsTreasuryExpenseType(t.Type))
            };
        }
    }
}
