using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا 14 و16 — لوحة صباح المكتب والمسودات الشهرية.
    /// بيانات اصطناعية فقط، بلا قاعدة حقيقية ولا Drive.
    /// </summary>
    [Collection("PermissionService")]
    public class MorningBoardMonthlyDraftTests
    {
        private static readonly DateTime Today = new(2026, 12, 14);

        private static TreasuryTransaction Treasury(
            string? from, string? to, decimal amount,
            TransactionType type = TransactionType.Income) => new()
            {
                Date = Today, Type = type, Amount = amount,
                FromAccount = from, ToAccount = to
            };

        private static Transaction ClientTx(
            int clientId, TransactionType type, decimal amount) => new()
            {
                ClientId = clientId, Type = type, Amount = amount, Date = Today
            };

        private static SmartAlert Alert(
            SmartAlertKind kind, NotificationPriority priority, DateTime? due) =>
            new(kind, priority, "عنوان", "تفصيل", null, due, "التاريخ");

        // ---------- بند 14: أرقام البطاقات من التعريفات الموحدة ----------

        [Fact]
        public void MorningBoard_TreasuryBreakdown_CustodyInsideTotal_OpenCounted()
        {
            var board = MorningBoardBuilder.Build(
                new[]
                {
                    Treasury("خارجي", "كاش", 1000m),
                    Treasury("كاش", "حساب بنكي", 300m, TransactionType.Transfer),
                    Treasury("حساب بنكي", "محفظة", 100m, TransactionType.Transfer),
                    Treasury("كاش", "عهدة إسلام", 250m, TransactionType.PettyCash),
                    Treasury("عهدة إسلام", "رسوم حكومية", 50m, TransactionType.OfficeExpense),
                    Treasury("كاش", "عهدة مصفاة", 70m, TransactionType.PettyCash),
                    Treasury("عهدة مصفاة", "كاش", 70m, TransactionType.Transfer),
                    // مرآة أتعاب إشراف في جدول الخزينة خطأً: لا تحرّك الرصيد
                    Treasury("كاش", "خارجي", 999m, TransactionType.SupervisionFeeAccrual),
                },
                Array.Empty<Transaction>(),
                Array.Empty<SupplierBalanceInput>(),
                Array.Empty<SmartAlert>(),
                Today);

            Assert.Equal(450m, board.Treasury.Cash);       // 1000-300-250-70+70
            Assert.Equal(200m, board.Treasury.Bank);       // 300-100
            Assert.Equal(100m, board.Treasury.Wallet);
            Assert.Equal(200m, board.Treasury.Custody);    // 250-50 (+0 مصفاة)
            Assert.Equal(950m, board.Treasury.Total);      // العهد داخلة لا فوقه
            Assert.Equal(1, board.OpenCustodyCount);       // المصفاة صفر لا تُعدّ
            Assert.Equal("عهدة إسلام", board.OpenCustodyByPerson.Single().Key);
        }

        [Fact]
        public void MorningBoard_ClientReceivables_NegativeBalancesOnly_ClientBalanceDefinition()
        {
            var board = MorningBoardBuilder.Build(
                Array.Empty<TreasuryTransaction>(),
                new[]
                {
                    // عميل 1: وارد 1000 − (مصروف 400 + مشتريات 200 + مرآة أتعاب 500) = -100
                    ClientTx(1, TransactionType.Income, 1000m),
                    ClientTx(1, TransactionType.Expense, 400m),
                    ClientTx(1, TransactionType.CostOfPurchase, 200m),
                    ClientTx(1, TransactionType.SupervisionFeeAccrual, 500m),
                    // إيداع ودفع عميل خارج تعريف رصيد العميل الضيق
                    ClientTx(1, TransactionType.Deposit, 5000m),
                    ClientTx(1, TransactionType.CustomerPayment, 5000m),
                    // عميل 2 موجب، وعميل 3 سالب 300
                    ClientTx(2, TransactionType.Income, 900m),
                    ClientTx(2, TransactionType.Expense, 100m),
                    ClientTx(3, TransactionType.Expense, 300m),
                },
                Array.Empty<SupplierBalanceInput>(),
                Array.Empty<SmartAlert>(),
                Today);

            Assert.Equal(400m, board.ClientReceivablesTotal);
            Assert.Equal(2, board.ClientReceivablesCount);
        }

        [Fact]
        public void MorningBoard_SupplierDue_PositiveBalancesOnly_NoNetting()
        {
            var board = MorningBoardBuilder.Build(
                Array.Empty<TreasuryTransaction>(),
                Array.Empty<Transaction>(),
                new[]
                {
                    new SupplierBalanceInput(1, 10000m, 4000m), // مستحق 6000
                    new SupplierBalanceInput(2, 1000m, 3000m),  // مدفوع زيادة -2000
                    new SupplierBalanceInput(3, 500m, 500m),    // صفر
                },
                Array.Empty<SmartAlert>(),
                Today);

            Assert.Equal(6000m, board.SupplierDueTotal);
            Assert.Equal(1, board.SupplierDueCount);
        }

        [Fact]
        public void MorningBoard_LicensesAndContracts_CountedFromSmartAlerts()
        {
            var board = MorningBoardBuilder.Build(
                Array.Empty<TreasuryTransaction>(),
                Array.Empty<Transaction>(),
                Array.Empty<SupplierBalanceInput>(),
                new[]
                {
                    Alert(SmartAlertKind.LicenseStalled, NotificationPriority.High, Today),
                    Alert(SmartAlertKind.LicenseStalled, NotificationPriority.Medium, Today),
                    Alert(SmartAlertKind.ContractExpiring, NotificationPriority.Critical, Today.AddDays(-3)),
                    Alert(SmartAlertKind.ContractExpiring, NotificationPriority.Medium, Today.AddDays(10)),
                    Alert(SmartAlertKind.Receivable, NotificationPriority.High, null),
                },
                Today);

            Assert.Equal(2, board.StalledLicensesCount);
            Assert.Equal(1, board.UrgentStalledLicensesCount);
            Assert.Equal(2, board.ExpiringContractsCount);
            Assert.Equal(1, board.ExpiredContractsCount);
            Assert.Equal(1, board.UpcomingContractsCount);
        }

        [Fact]
        public void MorningBoard_Load_SupplierDue_ExcludesClientDirectInvoicesAndTheirPayments()
        {
            using var context = NewInMemoryContext();
            context.PurchaseInvoices.AddRange(
                new PurchaseInvoice
                {
                    InvoiceNumber = "A", SupplierOrContractorId = 1,
                    TotalAmount = 10000m, Payer = PurchaseInvoicePayer.Office
                },
                new PurchaseInvoice
                {
                    InvoiceNumber = "B", SupplierOrContractorId = 1,
                    TotalAmount = 7000m, Payer = PurchaseInvoicePayer.ClientDirectPayable
                });
            context.SaveChanges();
            var clientDirectId = context.PurchaseInvoices
                .Single(i => i.InvoiceNumber == "B").ID;
            context.SupplierPayments.AddRange(
                new SupplierPayment
                {
                    SupplierOrContractorId = 1, Amount = 4000m,
                    PaymentMethod = "كاش", TransactionNumber = "1"
                },
                // دفعة مرتبطة خطأً بفاتورة عميل مباشرة: خارج رصيد المورد
                new SupplierPayment
                {
                    SupplierOrContractorId = 1, Amount = 7000m,
                    PaymentMethod = "كاش", TransactionNumber = "2",
                    PurchaseInvoiceId = clientDirectId
                });
            context.SaveChanges();

            var board = MorningBoardService.Load(context, Today);

            Assert.Equal(6000m, board.SupplierDueTotal);
            Assert.Equal(1, board.SupplierDueCount);
        }

        // ---------- بند 16: مسودة تكرار المصروفات ----------

        private static OfficeExpense Expense(
            int id, string description, decimal amount, DateTime date,
            string category = "إيجار", string receiver = "المالك",
            string payment = "كاش", string type = "مكتب") => new()
            {
                ID = id, Description = description, Amount = amount, Date = date,
                Category = category, Receiver = receiver,
                PaymentMethod = payment, ExpenseType = type
            };

        [Fact]
        public void ExpenseRepeat_ExcludesSalaries_ClampsDate_BlocksDuplicate()
        {
            var lastMonth = new[]
            {
                Expense(1, "إيجار المكتب", 6000m, new DateTime(2026, 11, 28)),
                Expense(2, "راتب إسلام — 11/2026", 10000m, new DateTime(2026, 11, 30),
                    category: MonthlyDraftService.SalaryCategory, receiver: "إسلام"),
                Expense(3, "كهرباء", 800m, new DateTime(2026, 11, 5),
                    category: "فواتير (كهرباء، مياه، إنترنت)", receiver: "شركة الكهرباء"),
            };
            var existing = new[]
            {
                // كهرباء هذا الشهر بنفس البيانات: مكرر مكتشف
                Expense(9, "كهرباء", 800m, new DateTime(2026, 12, 3),
                    category: "فواتير (كهرباء، مياه، إنترنت)", receiver: "شركة الكهرباء"),
            };

            var rows = MonthlyDraftService.BuildExpenseRepeatDraft(
                lastMonth, existing,
                new Dictionary<int, ExpenseMirrorInfo>(), Today);

            Assert.Equal(2, rows.Count); // الراتب مستبعد
            var rent = rows.Single(r => r.Description == "إيجار المكتب");
            Assert.True(rent.IsSelected);
            Assert.False(rent.IsBlocked);
            Assert.Equal(new DateTime(2026, 12, 14), rent.Date); // 28 مقصوص عند اليوم
            var electricity = rows.Single(r => r.Description == "كهرباء");
            Assert.True(electricity.IsBlocked);
            Assert.False(electricity.IsSelected);
            Assert.Contains("مكرر", electricity.StatusText);
        }

        [Fact]
        public void ExpenseRepeat_EditingBlockedRowAmount_UnblocksAfterRefresh()
        {
            var rows = MonthlyDraftService.BuildExpenseRepeatDraft(
                new[] { Expense(1, "كهرباء", 800m, new DateTime(2026, 11, 5),
                    category: "فواتير", receiver: "الشركة") },
                new[] { Expense(9, "كهرباء", 800m, new DateTime(2026, 12, 3),
                    category: "فواتير", receiver: "الشركة") },
                new Dictionary<int, ExpenseMirrorInfo>(), Today);
            Assert.True(rows[0].IsBlocked);

            rows[0].Amount = 950m;
            MonthlyDraftService.RefreshDuplicateFlags(
                rows,
                new[] { Expense(9, "كهرباء", 800m, new DateTime(2026, 12, 3),
                    category: "فواتير", receiver: "الشركة") },
                MonthlyDraftKind.ExpenseRepeat);

            Assert.False(rows[0].IsBlocked);
        }

        [Fact]
        public void ExpenseRepeat_CustodyWithoutOwner_BlockedUntilPaymentChanged()
        {
            var rows = MonthlyDraftService.BuildExpenseRepeatDraft(
                new[] { Expense(1, "رسوم", 400m, new DateTime(2026, 11, 10),
                    category: "ضرائب ورسوم", receiver: "جهة حكومية",
                    payment: OfficeExpenseCustodyEdit.CustodyPaymentMethod) },
                Array.Empty<OfficeExpense>(),
                new Dictionary<int, ExpenseMirrorInfo>(), Today);
            Assert.True(rows[0].IsBlocked);
            Assert.Contains("عهدة", rows[0].StatusText);

            rows[0].PaymentMethod = "كاش";
            MonthlyDraftService.RefreshDuplicateFlags(
                rows, Array.Empty<OfficeExpense>(), MonthlyDraftKind.ExpenseRepeat);
            Assert.False(rows[0].IsBlocked);
            Assert.Equal("كاش", rows[0].ResolvedFromAccount);
        }

        // ---------- بند 16: مسودة الرواتب ----------

        private static Employee Emp(
            int id, string name, decimal net,
            EmployeeStatus status = EmployeeStatus.Active) => new()
            {
                Id = id, Name = name, NetSalary = net, BaseSalary = net,
                Status = status, HireDate = new DateTime(2025, 1, 1)
            };

        [Fact]
        public void SalaryDraft_CurrentEmployeesNet_PaidFlagged_ZeroBlocked_ResignedExcluded()
        {
            var employees = new[]
            {
                Emp(1, "إسلام", 10000m),
                Emp(2, "سارة", 8000m, EmployeeStatus.OnLeave),
                Emp(3, "خالد", 0m),
                Emp(4, "منتهي", 5000m, EmployeeStatus.Resigned),
            };
            var existing = new[]
            {
                // راتب سارة أُدخل يدويًا بوصف مختلف: يُلتقط بالمستلم والفئة
                Expense(9, "مرتب الشهر", 8000m, new DateTime(2026, 12, 1),
                    category: MonthlyDraftService.SalaryCategory, receiver: "سارة"),
            };

            var rows = MonthlyDraftService.BuildSalaryDraft(employees, existing, Today);

            Assert.Equal(3, rows.Count);
            var islam = rows.Single(r => r.Receiver == "إسلام");
            Assert.True(islam.IsSelected);
            Assert.Equal(10000m, islam.Amount);
            Assert.Equal(MonthlyDraftService.SalaryCategory, islam.Category);
            var sara = rows.Single(r => r.Receiver == "سارة");
            Assert.True(sara.IsBlocked);
            Assert.False(sara.IsSelected);
            Assert.Contains("دُفع هذا الشهر", sara.StatusText);
            var khaled = rows.Single(r => r.Receiver == "خالد");
            Assert.True(khaled.IsBlocked);
            Assert.Contains("صفر", khaled.StatusText);
        }

        [Fact]
        public void ValidateSelection_RejectsEmptyAndWithinDraftDuplicates()
        {
            var rows = MonthlyDraftService.BuildSalaryDraft(
                new[] { Emp(1, "إسلام", 10000m) },
                Array.Empty<OfficeExpense>(), Today);
            rows[0].IsSelected = false;
            Assert.NotEmpty(MonthlyDraftService.ValidateSelection(rows));

            rows[0].IsSelected = true;
            var twin = MonthlyDraftService.BuildSalaryDraft(
                new[] { Emp(1, "إسلام", 10000m) },
                Array.Empty<OfficeExpense>(), Today);
            rows.Add(twin[0]);
            Assert.Contains(MonthlyDraftService.ValidateSelection(rows),
                e => e.Contains("متماثلان"));
        }

        // ---------- بند 16: الإدخال بالنموذج الأصلي ومنع التكرار عند الإدخال ----------

        private static AppDbContext NewInMemoryContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(
                    InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new AppDbContext(options);
        }

        [Fact]
        public void ApplyDraft_InsertsExpenseWithTreasuryMirror()
        {
            using var context = NewInMemoryContext();
            context.TreasuryAccounts.Add(new TreasuryAccount { AccountName = "كاش" });
            context.SaveChanges();

            var rows = MonthlyDraftService.BuildSalaryDraft(
                new[] { Emp(1, "إسلام", 10000m) },
                Array.Empty<OfficeExpense>(), Today);
            var (count, total) = MonthlyDraftService.ApplyDraft(
                context, rows, MonthlyDraftKind.Salary,
                currentUserEmployeeId: null, createdByUserId: 7,
                createdByUsername: "مدير");

            Assert.Equal(1, count);
            Assert.Equal(10000m, total);
            var expense = context.OfficeExpenses.Single();
            Assert.Equal(MonthlyDraftService.SalaryCategory, expense.Category);
            Assert.Equal("إسلام", expense.Receiver);
            var mirror = context.TreasuryTransactions.Single();
            Assert.Equal(TransactionType.OfficeExpense, mirror.Type);
            Assert.Equal(expense.ID, mirror.RelatedAccountId);
            Assert.Equal("كاش", mirror.FromAccount);
            Assert.Equal("مصروفات مكتب", mirror.ToAccount);
            Assert.Equal(10000m, mirror.Amount);
        }

        [Fact]
        public void ApplyDraft_SalaryPaidAfterPreview_ThrowsAndInsertsNothing()
        {
            using var context = NewInMemoryContext();
            context.TreasuryAccounts.Add(new TreasuryAccount { AccountName = "كاش" });
            context.SaveChanges();

            var rows = MonthlyDraftService.BuildSalaryDraft(
                new[] { Emp(1, "إسلام", 10000m) },
                Array.Empty<OfficeExpense>(), Today);

            // راتب دُفع يدويًا بعد فتح المعاينة
            context.OfficeExpenses.Add(Expense(0, "راتب يدوي", 10000m, Today,
                category: MonthlyDraftService.SalaryCategory, receiver: "إسلام"));
            context.SaveChanges();

            Assert.Throws<InvalidOperationException>(() =>
                MonthlyDraftService.ApplyDraft(
                    context, rows, MonthlyDraftKind.Salary, null, 7, "مدير"));
            Assert.Equal(1, context.OfficeExpenses.Count()); // اليدوي فقط
            Assert.Empty(context.TreasuryTransactions);
        }

        [Fact]
        public void ApplyDraft_MissingTreasuryAccount_ThrowsAndInsertsNothing()
        {
            using var context = NewInMemoryContext();
            var rows = MonthlyDraftService.BuildExpenseRepeatDraft(
                new[] { Expense(1, "إيجار", 6000m, new DateTime(2026, 11, 1),
                    payment: "فيزا") },
                Array.Empty<OfficeExpense>(),
                new Dictionary<int, ExpenseMirrorInfo>(), Today);

            Assert.Throws<InvalidOperationException>(() =>
                MonthlyDraftService.ApplyDraft(
                    context, rows, MonthlyDraftKind.ExpenseRepeat, null, 7, "مدير"));
            Assert.Empty(context.OfficeExpenses);
        }
    }
}
