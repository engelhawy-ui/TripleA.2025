using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهمة 58 (ميزانية وفعلي/موازنة وموردون
    /// وعقود وفواتير واعتمادات ومطابقة بنكية وإقفال شهري
    /// محفوظة): خدمة قسم الاتحاد فوق كيانات 57/58.
    /// الفعلي بلا ازدواج: مصروفات الاتحاد القائمة هي مال
    /// المصروف، وتصنيفها احتياطيًا من مرآة Plan4 إن وُجد،
    /// وتحصيل الإيراد سدادات القائمة + تخصيصات إيصالات
    /// Plan4 القائمة. سداد فاتورة مورد يكتب مصروف الاتحاد
    /// القائم وتصنيفه ويختم الفاتورة مسددة في حفظ واحد.
    /// </summary>
    public sealed record OwnersPeriodCloseSnapshotInput(
        decimal TotalCharged, decimal TotalCollected,
        decimal TotalExpenses, decimal FundBalance,
        decimal TotalArrears, string SnapshotText);

    public sealed class OwnersSectionBudgetService
    {
        /// <summary>بند إيراد التحصيل الفعلي في فعلي/موازنة.</summary>
        public const string CollectionCategory =
            "تحصيل مطالبات الاتحاد";

        private readonly DbContext _context;
        private readonly OwnersSectionMoneyService _money;

        public OwnersSectionBudgetService(DbContext context)
        {
            _context = context
                ?? throw new ArgumentNullException(nameof(context));
            _money = new OwnersSectionMoneyService(context);
        }

        // ===================== ميزانية =====================

        public async Task<Plan4OwnersBudget?> GetBudgetAsync(
            long plan4AssociationId, int year,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersBudget>().AsNoTracking()
                .FirstOrDefaultAsync(b =>
                    b.AssociationId == plan4AssociationId
                    && b.Year == year, cancellationToken);
        }

        public async Task<Plan4OwnersBudget> SaveBudgetAsync(
            long plan4AssociationId, int year, string title,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (plan4AssociationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            if (year < 2000 || year > 2100)
                throw Fail("سنة الميزانية غير صالحة.");
            title = RequireText(title, "عنوان الميزانية", 300);
            var budget = await _context.Set<Plan4OwnersBudget>()
                .FirstOrDefaultAsync(b =>
                    b.AssociationId == plan4AssociationId
                    && b.Year == year, cancellationToken);
            if (budget == null)
            {
                budget = new Plan4OwnersBudget
                {
                    AssociationId = plan4AssociationId,
                    Year = year,
                    Title = title,
                    Status = Plan4OwnersBudgetStatus.Draft,
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                _context.Set<Plan4OwnersBudget>().Add(budget);
            }
            else
            {
                budget.Title = title;
                budget.RowVersion++;
                budget.UpdatedAtUtc = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return budget;
        }

        /// <summary>
        /// حد اعتماد الصرف من سياسة الاتحاد السارية (مهمة
        /// 60): فوق الحد للمسؤول وحده، وبلا حد مضبوط لا
        /// قيد مفترض.
        /// </summary>
        private async Task RequireWithinApprovalLimitAsync(
            long associationId, decimal amount, DateOnly asOf,
            CancellationToken cancellationToken)
        {
            var policy = await _money.CurrentPolicyAsync(
                associationId, asOf, cancellationToken);
            OwnersSectionAccess.RequireWithinApprovalLimit(
                amount, policy?.ApprovalLimitAmount);
        }

        public async Task<Plan4OwnersBudget> ApproveBudgetAsync(
            long budgetId, string approvedBy, DateOnly approvedOn,
            string? resolutionReference,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (budgetId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Approve);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            var budget = await _context.Set<Plan4OwnersBudget>()
                .FirstOrDefaultAsync(b => b.Id == budgetId,
                    cancellationToken)
                ?? throw Fail("الميزانية غير موجودة.");
            if (budget.Status == Plan4OwnersBudgetStatus.Approved)
                throw Fail("الميزانية معتمدة أصلًا.");
            if (!await _context.Set<Plan4OwnersBudgetLine>()
                    .AnyAsync(l => l.BudgetId == budgetId,
                        cancellationToken))
                throw Fail(
                    "لا اعتماد لميزانية بلا سطور — أضف سطرًا " +
                    "واحدًا على الأقل أولًا.");
            decimal expenseTotal = await _context
                .Set<Plan4OwnersBudgetLine>().AsNoTracking()
                .Where(l => l.BudgetId == budgetId
                    && l.Kind == Plan4OwnersBudgetLineKind.Expense)
                .Select(l => (decimal?)l.PlannedAmount)
                .SumAsync(cancellationToken) ?? 0m;
            await RequireWithinApprovalLimitAsync(
                budget.AssociationId, expenseTotal, approvedOn,
                cancellationToken);
            budget.Status = Plan4OwnersBudgetStatus.Approved;
            budget.ApprovedBy = RequireText(
                approvedBy, "معتمد الميزانية", 200);
            budget.ApprovedOn = approvedOn;
            budget.ResolutionReference = Clean(
                resolutionReference, 200);
            budget.RowVersion++;
            budget.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return budget;
        }

        public async Task<Plan4OwnersBudgetLine>
            SaveBudgetLineAsync(
                long budgetId, OwnersBudgetLineKind kind,
                string category, OwnersFundKind fundKind,
                decimal plannedAmount, string? notes,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (budgetId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            var budget = await _context.Set<Plan4OwnersBudget>()
                .FirstOrDefaultAsync(b => b.Id == budgetId,
                    cancellationToken)
                ?? throw Fail("الميزانية غير موجودة.");
            if (budget.Status == Plan4OwnersBudgetStatus.Closed)
                throw Fail("ميزانية مغلقة لا تُعدَّل سطورها.");
            category = RequireText(category, "بند الميزانية", 100);
            if (plannedAmount < 0m
                || Math.Round(plannedAmount, 2) != plannedAmount)
                throw Fail(
                    "المبلغ المخطط لا يكون سالبًا وبقرشين على الأكثر.");
            var line = await _context.Set<Plan4OwnersBudgetLine>()
                .FirstOrDefaultAsync(l => l.BudgetId == budgetId
                    && l.Kind == (Plan4OwnersBudgetLineKind)kind
                    && l.Category == category
                    && l.FundKind == (Plan4OwnersFundKind)fundKind,
                    cancellationToken);
            if (line == null)
            {
                line = new Plan4OwnersBudgetLine
                {
                    BudgetId = budgetId,
                    AssociationId = budget.AssociationId,
                    Kind = (Plan4OwnersBudgetLineKind)kind,
                    Category = category,
                    FundKind = (Plan4OwnersFundKind)fundKind,
                    PlannedAmount = plannedAmount,
                    Notes = Clean(notes, 500),
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                _context.Set<Plan4OwnersBudgetLine>().Add(line);
            }
            else
            {
                line.PlannedAmount = plannedAmount;
                line.Notes = Clean(notes, 500);
                line.RowVersion++;
                line.UpdatedAtUtc = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return line;
        }

        /// <summary>
        /// فعلي/موازنة سنة: مخطط من سطور الميزانية وفعلي
        /// من مصروفات الاتحاد القائمة المسجلة (ببندها،
        /// وصندوقها من تصنيف Plan4 إن صُنّفت) وتحصيل
        /// سدادات القائمة وتخصيصات إيصالات Plan4 القائمة.
        /// </summary>
        public async Task<OwnersBudgetVariance> BudgetVarianceAsync(
            long plan4AssociationId, int existingAssociationId,
            int year,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var budget = await GetBudgetAsync(
                plan4AssociationId, year, cancellationToken);
            var planLines = budget == null
                ? new List<OwnersBudgetPlanLine>()
                : await _context.Set<Plan4OwnersBudgetLine>()
                    .AsNoTracking()
                    .Where(l => l.BudgetId == budget.Id)
                    .Select(l => new OwnersBudgetPlanLine(
                        (OwnersBudgetLineKind)l.Kind, l.Category,
                        (OwnersFundKind)l.FundKind,
                        l.PlannedAmount))
                    .ToListAsync(cancellationToken);

            var actuals = new List<OwnersBudgetActualMovement>();
            var classified = await _context
                .Set<Plan4OwnersFundExpense>().AsNoTracking()
                .Where(e => e.AssociationId == plan4AssociationId
                    && e.Reference != null
                    && e.Reference.StartsWith("existing-expense:"))
                .ToListAsync(cancellationToken);
            var fundByExistingExpenseId = new Dictionary<int,
                OwnersFundKind>();
            foreach (var expense in classified)
                if (int.TryParse(
                        expense.Reference!["existing-expense:"
                            .Length..], out int existingId))
                    fundByExistingExpenseId[existingId] =
                        (OwnersFundKind)expense.FundKind;

            var existingExpenses = await _context
                .Set<OwnersExpense>().AsNoTracking()
                .Where(e => e.AssociationId == existingAssociationId
                    && e.Status
                        == OwnersUnionConstants.ExpenseRecorded
                    && e.ExpenseDate.Year == year)
                .ToListAsync(cancellationToken);
            actuals.AddRange(existingExpenses.Select(e =>
                new OwnersBudgetActualMovement(
                    OwnersBudgetLineKind.Expense, e.Category,
                    fundByExistingExpenseId.TryGetValue(
                        e.Id, out var fund)
                        ? fund : OwnersFundKind.Operating,
                    e.Amount,
                    DateOnly.FromDateTime(e.ExpenseDate))));

            var payments = await _context.Set<OwnersPayment>()
                .AsNoTracking()
                .Where(p => !p.IsReversed
                    && p.PaidAt.Year == year
                    && p.ChargeLine.Charge.AssociationId
                        == existingAssociationId
                    && p.ChargeLine.Charge.Status
                        == OwnersUnionConstants.ChargeIssued)
                .Select(p => new { p.Amount, p.PaidAt })
                .ToListAsync(cancellationToken);
            actuals.AddRange(payments.Select(p =>
                new OwnersBudgetActualMovement(
                    OwnersBudgetLineKind.Income, CollectionCategory,
                    OwnersFundKind.Operating, p.Amount,
                    DateOnly.FromDateTime(p.PaidAt))));

            var allocations = await _context
                .Set<Plan4OwnersReceiptAllocation>().AsNoTracking()
                .Where(a => !a.IsReversed
                    && a.AllocationDate.Year == year)
                .Join(_context.Set<Plan4OwnersClaim>(),
                    a => a.ClaimId, c => c.Id,
                    (a, c) => new { a, c })
                .Where(x => x.c.AssociationId
                    == plan4AssociationId)
                .Select(x => new
                {
                    x.a.Amount,
                    x.a.AllocationDate,
                    x.c.FundKind
                })
                .ToListAsync(cancellationToken);
            actuals.AddRange(allocations.Select(a =>
                new OwnersBudgetActualMovement(
                    OwnersBudgetLineKind.Income, CollectionCategory,
                    (OwnersFundKind)a.FundKind, a.Amount,
                    a.AllocationDate)));

            return OwnersBudgetLogic.BuildVariance(
                year, planLines, actuals);
        }

        // ===================== موردون وفواتير =====================

        public async Task<Plan4OwnersVendor> AddVendorAsync(
            Plan4OwnersVendor vendor,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (vendor.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (vendor == null)
                throw new ArgumentNullException(nameof(vendor));
            vendor.Name = RequireText(vendor.Name, "اسم المورد", 200);
            vendor.Phone = Clean(vendor.Phone, 50);
            vendor.TaxId = Clean(vendor.TaxId, 50);
            vendor.CreatedAtUtc = DateTime.UtcNow;
            vendor.UpdatedAtUtc = vendor.CreatedAtUtc;
            _context.Set<Plan4OwnersVendor>().Add(vendor);
            await _context.SaveChangesAsync(cancellationToken);
            return vendor;
        }

        public async Task<IReadOnlyList<Plan4OwnersVendor>>
            ListVendorsAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersVendor>().AsNoTracking()
                .Where(v => v.AssociationId == plan4AssociationId)
                .OrderBy(v => v.Name)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersVendorContract>
            AddVendorContractAsync(
                Plan4OwnersVendorContract contract,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (contract.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (contract == null)
                throw new ArgumentNullException(nameof(contract));
            contract.Title = RequireText(
                contract.Title, "عنوان عقد المورد", 300);
            contract.Category = RequireText(
                contract.Category, "بند عقد المورد", 100);
            if (contract.TotalAmount <= 0m)
                throw Fail("إجمالي عقد المورد يجب أن يكون موجبًا.");
            if (contract.EndDate is { } end
                && end < contract.StartDate)
                throw Fail("نهاية عقد المورد لا تسبق بدايته.");
            if (!await _context.Set<Plan4OwnersVendor>()
                    .AnyAsync(v => v.Id == contract.VendorId
                        && v.AssociationId
                            == contract.AssociationId,
                        cancellationToken))
                throw Fail("مورد العقد ليس من اتحاد العقد نفسه.");
            contract.CreatedAtUtc = DateTime.UtcNow;
            contract.UpdatedAtUtc = contract.CreatedAtUtc;
            _context.Set<Plan4OwnersVendorContract>().Add(contract);
            await _context.SaveChangesAsync(cancellationToken);
            return contract;
        }

        public async Task<IReadOnlyList<Plan4OwnersVendorContract>>
            ListVendorContractsAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersVendorContract>()
                .AsNoTracking()
                .Where(c => c.AssociationId == plan4AssociationId)
                .OrderByDescending(c => c.StartDate)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersVendorInvoice>
            AddVendorInvoiceAsync(
                Plan4OwnersVendorInvoice invoice,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (invoice.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (invoice == null)
                throw new ArgumentNullException(nameof(invoice));
            invoice.InvoiceNumber = RequireText(
                invoice.InvoiceNumber, "رقم فاتورة المورد", 100);
            invoice.Category = RequireText(
                invoice.Category, "بند فاتورة المورد", 100);
            if (invoice.Amount <= 0m
                || Math.Round(invoice.Amount, 2) != invoice.Amount)
                throw Fail(
                    "مبلغ فاتورة المورد موجب وبقرشين على الأكثر.");
            if (invoice.DueDate < invoice.InvoiceDate)
                throw Fail(
                    "استحقاق فاتورة المورد لا يسبق تاريخها.");
            if (!await _context.Set<Plan4OwnersVendor>()
                    .AnyAsync(v => v.Id == invoice.VendorId
                        && v.AssociationId == invoice.AssociationId,
                        cancellationToken))
                throw Fail("مورد الفاتورة ليس من اتحاد الفاتورة.");
            if (invoice.ContractId is { } contractId)
            {
                var contract = await _context
                    .Set<Plan4OwnersVendorContract>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == contractId
                        && c.AssociationId == invoice.AssociationId
                        && c.VendorId == invoice.VendorId,
                        cancellationToken)
                    ?? throw Fail(
                        "عقد الفاتورة ليس لموردها في الاتحاد نفسه.");
                var siblings = await _context
                    .Set<Plan4OwnersVendorInvoice>().AsNoTracking()
                    .Where(i => i.ContractId == contractId)
                    .Select(i => new
                    {
                        i.Amount,
                        Status = (OwnersVendorInvoiceStatus)i.Status
                    })
                    .ToListAsync(cancellationToken);
                decimal remaining =
                    OwnersVendorInvoiceLogic.ContractRemaining(
                        contract.TotalAmount,
                        siblings.Select(s => (s.Amount, s.Status)));
                if (invoice.Amount > remaining)
                    throw Fail(
                        $"فاتورة المورد {invoice.Amount:0.00} " +
                        $"تتجاوز متبقي سقف عقدها {remaining:0.00} — " +
                        "قرار تجاوز صريح أو عقد ملحق أولًا.");
            }
            if (await _context.Set<Plan4OwnersVendorInvoice>()
                    .AnyAsync(i =>
                        i.AssociationId == invoice.AssociationId
                        && i.VendorId == invoice.VendorId
                        && i.InvoiceNumber == invoice.InvoiceNumber,
                        cancellationToken))
                throw Fail(
                    $"رقم فاتورة المورد {invoice.InvoiceNumber} " +
                    "مسجل أصلًا لهذا المورد — لا ازدواج.");
            invoice.Status = Plan4OwnersVendorInvoiceStatus.Received;
            invoice.ApprovedBy = null;
            invoice.ApprovedOn = null;
            invoice.PaidOn = null;
            invoice.PaymentReference = null;
            invoice.RejectReason = null;
            invoice.CreatedAtUtc = DateTime.UtcNow;
            invoice.UpdatedAtUtc = invoice.CreatedAtUtc;
            _context.Set<Plan4OwnersVendorInvoice>().Add(invoice);
            await _context.SaveChangesAsync(cancellationToken);
            return invoice;
        }

        public async Task<IReadOnlyList<Plan4OwnersVendorInvoice>>
            ListVendorInvoicesAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersVendorInvoice>()
                .AsNoTracking()
                .Where(i => i.AssociationId == plan4AssociationId)
                .OrderBy(i => i.DueDate).ThenBy(i => i.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersVendorInvoice>
            ApproveVendorInvoiceAsync(
                long invoiceId, string approvedBy,
                DateOnly approvedOn,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (invoiceId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Approve);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            var invoice = await RequireInvoiceAsync(
                invoiceId, cancellationToken);
            OwnersVendorInvoiceLogic.RequireCanApprove(
                (OwnersVendorInvoiceStatus)invoice.Status,
                approvedBy);
            await RequireWithinApprovalLimitAsync(
                invoice.AssociationId, invoice.Amount, approvedOn,
                cancellationToken);
            invoice.Status = Plan4OwnersVendorInvoiceStatus.Approved;
            invoice.ApprovedBy = RequireText(
                approvedBy, "معتمد فاتورة المورد", 200);
            invoice.ApprovedOn = approvedOn;
            Touch(invoice);
            await _context.SaveChangesAsync(cancellationToken);
            return invoice;
        }

        public async Task<Plan4OwnersVendorInvoice>
            RejectVendorInvoiceAsync(
                long invoiceId, string reason,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (invoiceId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            var invoice = await RequireInvoiceAsync(
                invoiceId, cancellationToken);
            OwnersVendorInvoiceLogic.RequireCanReject(
                (OwnersVendorInvoiceStatus)invoice.Status, reason);
            invoice.Status = Plan4OwnersVendorInvoiceStatus.Rejected;
            invoice.RejectReason = RequireText(
                reason, "سبب رفض فاتورة المورد", 500);
            Touch(invoice);
            await _context.SaveChangesAsync(cancellationToken);
            return invoice;
        }

        /// <summary>
        /// سداد فاتورة معتمدة: مصروف في جداول الاتحاد
        /// القائمة ببندها (مال المصروف الواحد)، وتصنيف
        /// احتياطي في Plan4 إن كان صندوقها الاحتياطي،
        /// وختم الفاتورة مسددة بمرجعها — حفظ واحد.
        /// الوديعة لا تُصرف فاتورة أبدًا.
        /// </summary>
        public async Task<Plan4OwnersVendorInvoice>
            PayVendorInvoiceAsync(
                long invoiceId, int existingAssociationId,
                DateOnly paidOn, string paymentReference,
                string? method,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (invoiceId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            var invoice = await RequireInvoiceAsync(
                invoiceId, cancellationToken);
            OwnersVendorInvoiceLogic.RequireCanPay(
                (OwnersVendorInvoiceStatus)invoice.Status,
                paymentReference);
            await RequireWithinApprovalLimitAsync(
                invoice.AssociationId, invoice.Amount, paidOn,
                cancellationToken);
            if (invoice.FundKind == Plan4OwnersFundKind.Deposit)
                throw Fail(
                    "الوديعة أمانة لا تُصرف فاتورة مورد — " +
                    "غيّر صندوق الفاتورة بقرار موثق.");
            await _money.RequirePeriodOpenAsync(
                invoice.AssociationId, paidOn, cancellationToken);
            var vendor = await _context.Set<Plan4OwnersVendor>()
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == invoice.VendorId,
                    cancellationToken);
            var expense = new OwnersExpense
            {
                AssociationId = existingAssociationId,
                Category = invoice.Category,
                Title = Truncate(
                    $"فاتورة مورد {invoice.InvoiceNumber} — " +
                    (vendor?.Name ?? "مورد"), 200),
                Amount = invoice.Amount,
                ExpenseDate = paidOn.ToDateTime(TimeOnly.MinValue),
                Method = Clean(method, 50),
                Reference = RequireText(
                    paymentReference, "مرجع سداد فاتورة المورد",
                    100),
                Notes = "سداد فاتورة مورد معتمدة من قسم اتحاد " +
                    "الملاك خطة 4 — صندوق " +
                    ((OwnersFundKind)invoice.FundKind).ArabicName(),
                Status = OwnersUnionConstants.ExpenseRecorded,
                CreatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            _context.Set<OwnersExpense>().Add(expense);
            await _context.SaveChangesAsync(cancellationToken);

            if (invoice.FundKind == Plan4OwnersFundKind.Reserve)
            {
                _context.Set<Plan4OwnersFundExpense>().Add(
                    new Plan4OwnersFundExpense
                    {
                        AssociationId = invoice.AssociationId,
                        FundKind = Plan4OwnersFundKind.Reserve,
                        Amount = invoice.Amount,
                        ExpenseDate = paidOn,
                        Title = expense.Title,
                        Reference = $"existing-expense:{expense.Id}",
                        CreatedAtUtc = DateTime.UtcNow
                    });
            }
            invoice.Status = Plan4OwnersVendorInvoiceStatus.Paid;
            invoice.PaidOn = paidOn;
            invoice.PaymentReference = RequireText(
                paymentReference, "مرجع سداد فاتورة المورد", 200);
            Touch(invoice);
            await _context.SaveChangesAsync(cancellationToken);
            return invoice;
        }

        // ===================== بنك ومطابقة =====================

        public async Task<Plan4OwnersBankAccount>
            AddBankAccountAsync(
                Plan4OwnersBankAccount account,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (account.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (account == null)
                throw new ArgumentNullException(nameof(account));
            account.Name = RequireText(
                account.Name, "اسم الحساب البنكي", 200);
            account.BankName = Clean(account.BankName, 200);
            account.AccountReference =
                Clean(account.AccountReference, 100);
            account.CreatedAtUtc = DateTime.UtcNow;
            account.UpdatedAtUtc = account.CreatedAtUtc;
            _context.Set<Plan4OwnersBankAccount>().Add(account);
            await _context.SaveChangesAsync(cancellationToken);
            return account;
        }

        public async Task<IReadOnlyList<Plan4OwnersBankAccount>>
            ListBankAccountsAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersBankAccount>()
                .AsNoTracking()
                .Where(a => a.AssociationId == plan4AssociationId)
                .OrderBy(a => a.Name)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersBankStatementLine>
            AddBankStatementLineAsync(
                Plan4OwnersBankStatementLine line,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (line.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (line == null)
                throw new ArgumentNullException(nameof(line));
            line.Description = RequireText(
                line.Description, "بيان سطر كشف البنك", 300);
            if (line.Amount == 0m
                || Math.Round(line.Amount, 2) != line.Amount)
                throw Fail(
                    "مبلغ سطر الكشف موقّع غير صفري وبقرشين.");
            if (!await _context.Set<Plan4OwnersBankAccount>()
                    .AnyAsync(a => a.Id == line.BankAccountId
                        && a.AssociationId == line.AssociationId,
                        cancellationToken))
                throw Fail("حساب سطر الكشف ليس من اتحاده.");
            line.Status = Plan4OwnersBankLineStatus.Unmatched;
            line.MatchedKind = null;
            line.MatchedReference = null;
            line.CreatedAtUtc = DateTime.UtcNow;
            line.UpdatedAtUtc = line.CreatedAtUtc;
            _context.Set<Plan4OwnersBankStatementLine>().Add(line);
            await _context.SaveChangesAsync(cancellationToken);
            return line;
        }

        public async Task<IReadOnlyList<Plan4OwnersBankStatementLine>>
            ListBankStatementLinesAsync(
                long bankAccountId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4BankAccount(_context, bankAccountId);
            return await _context.Set<Plan4OwnersBankStatementLine>()
                .AsNoTracking()
                .Where(l => l.BankAccountId == bankAccountId)
                .OrderBy(l => l.LineDate).ThenBy(l => l.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// حركات دفترية للمطابقة من مال الاتحاد كله:
        /// سدادات القائمة وإيصالات Plan4 واردًا، ومصروفات
        /// القائمة وردود الدفع المقدم صادرًا، وعكس الإيصال
        /// حركة صادرة برقم عكسه. بحساب بنكي واحد نشط تكون
        /// المطابقة تامة المعنى؛ بتعدد الحسابات تُقرأ
        /// إرشادية حتى تُصنف الحركات بحسابها.
        /// </summary>
        public async Task<IReadOnlyList<OwnersBookMovement>>
            BookMovementsAsync(
                long plan4AssociationId, int existingAssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39/60: قراءة حركات دفترية فقط —
            // نفس بوابة قراءة المطابقة بلا حفظ (عضو المجلس
            // يقرأ اتحاده، والمشاهد بلا سجلات مالية مرفوض)؛
            // كانت Edit فكسرت قراءة المجلس الموثقة في
            // ReconcileBankAccountAsync.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (plan4AssociationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View,
                AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var movements = new List<OwnersBookMovement>();
            var payments = await _context.Set<OwnersPayment>()
                .AsNoTracking()
                .Where(p => p.ChargeLine.Charge.AssociationId
                        == existingAssociationId
                    && p.ChargeLine.Charge.Status
                        == OwnersUnionConstants.ChargeIssued)
                .Select(p => new { p.Id, p.Amount, p.PaidAt, p.IsReversed, p.ReversedAtUtc, p.ReversalReason })
                .ToListAsync(cancellationToken);
            movements.AddRange(payments.Select(p =>
                new OwnersBookMovement(
                    "سداد قائم", $"PAY-{p.Id}",
                    DateOnly.FromDateTime(p.PaidAt), p.Amount,
                    "سداد وحدة في جداول الاتحاد القائمة")));
            // عكس PAY حركة صادرة بتاريخ عكسه للمطابقة
            // البنكية، فلا يبقى السداد المعكوس واردًا وحده.
            movements.AddRange(payments
                .Where(p => p.IsReversed
                    && p.ReversedAtUtc.HasValue)
                .Select(p => new OwnersBookMovement(
                    "عكس سداد قائم", $"PAY-{p.Id}-REV",
                    DateOnly.FromDateTime(
                        p.ReversedAtUtc!.Value),
                    -p.Amount,
                    p.ReversalReason
                        ?? "عكس سداد قائم")));
            var expenses = await _context.Set<OwnersExpense>()
                .AsNoTracking()
                .Where(e => e.AssociationId == existingAssociationId
                    && e.Status
                        == OwnersUnionConstants.ExpenseRecorded)
                .Select(e => new
                {
                    e.Id, e.Amount, e.ExpenseDate, e.Title
                })
                .ToListAsync(cancellationToken);
            movements.AddRange(expenses.Select(e =>
                new OwnersBookMovement(
                    "مصروف قائم", $"EXP-{e.Id}",
                    DateOnly.FromDateTime(e.ExpenseDate),
                    -e.Amount, e.Title)));
            var receipts = await _context.Set<Plan4OwnersReceipt>()
                .AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId)
                .ToListAsync(cancellationToken);
            foreach (var receipt in receipts)
            {
                movements.Add(new OwnersBookMovement(
                    "إيصال Plan4", receipt.Number,
                    receipt.ReceiptDate, receipt.Amount,
                    "إيصال تحصيل مرقم"));
                if (receipt.Status
                        == Plan4OwnersReceiptStatus.Reversed
                    && receipt.ReversalNumber != null
                    && receipt.ReversalDate is { } reversalDate)
                    movements.Add(new OwnersBookMovement(
                        "عكس إيصال", receipt.ReversalNumber,
                        reversalDate, -receipt.Amount,
                        $"عكس الإيصال {receipt.Number}"));
            }
            var refunds = await _context
                .Set<Plan4OwnersAdvanceRefund>().AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId)
                .ToListAsync(cancellationToken);
            movements.AddRange(refunds.Select(r =>
                new OwnersBookMovement(
                    "رد دفع مقدم", $"REF-{r.Id}", r.RefundDate,
                    -r.Amount, r.Reason)));
            return movements
                .OrderBy(m => m.Date)
                .ThenBy(m => m.Reference, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// مطابقة حساب بنكي وحفظ أزواجها الجديدة على سطور
        /// الكشف. السطور المطابَقة سابقًا تبقى، والمتجاهَلة
        /// خارج الحساب، والفرق وغير المطابَق يرجعان كما هما.
        /// </summary>
        public async Task<OwnersBankReconciliation>
            ReconcileBankAccountAsync(
                long bankAccountId, int existingAssociationId,
                bool persistMatches = true,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            // مهمة 60: بلا حفظ فهي قراءة (عضو المجلس
            // لاتحاده)، وبحفظ الأزواج فهي تعديل للمكتب.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (bankAccountId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                persistMatches
                    ? RecordAction.Edit
                    : RecordAction.View,
                persistMatches
                    ? null
                    : AppPermission.ViewFinancialRecords);
            // مهمة 60 (إكمال): حفظ أزواج المطابقة كتابة
            // بصلاحية تعديل — عضو المجلس/العارض يقرأ
            // المطابقة بلا حفظ فقط، ونطاقه حساب اتحاده.
            OwnersSectionAccess.Require(persistMatches
                ? OwnersSectionAction.Edit
                : OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4BankAccount(
                _context, bankAccountId);
            var account = await _context
                .Set<Plan4OwnersBankAccount>().AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == bankAccountId,
                    cancellationToken)
                ?? throw Fail("الحساب البنكي غير موجود.");
            var lines = await _context
                .Set<Plan4OwnersBankStatementLine>()
                .Where(l => l.BankAccountId == bankAccountId)
                .OrderBy(l => l.LineDate).ThenBy(l => l.Id)
                .ToListAsync(cancellationToken);
            var movements = await BookMovementsAsync(
                account.AssociationId, existingAssociationId,
                cancellationToken);
            var result = OwnersBankReconciliationLogic.Reconcile(
                account.OpeningBalance,
                lines.Select(l => new OwnersBankStatementLineSnapshot(
                    l.Id, l.LineDate, l.Description, l.Amount,
                    l.MatchedReference ?? l.Reference,
                    l.Status == Plan4OwnersBankLineStatus.Matched,
                    l.Status == Plan4OwnersBankLineStatus.Ignored))
                    .ToList(),
                movements);
            if (persistMatches && result.Matches.Count > 0)
            {
                var byId = lines.ToDictionary(l => l.Id);
                foreach (var match in result.Matches)
                {
                    var line = byId[match.StatementLineId];
                    line.Status = Plan4OwnersBankLineStatus.Matched;
                    line.MatchedKind = match.BookKind;
                    line.MatchedReference = match.BookReference;
                    line.MatchNote =
                        "مطابقة تلقائية بمبلغ موقّع متطابق " +
                        "وتاريخ داخل النافذة.";
                    line.RowVersion++;
                    line.UpdatedAtUtc = DateTime.UtcNow;
                }
                await _context.SaveChangesAsync(cancellationToken);
            }
            return result;
        }

        public async Task IgnoreBankStatementLineAsync(
            long lineId, string reason,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (lineId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            var line = await _context
                .Set<Plan4OwnersBankStatementLine>()
                .FirstOrDefaultAsync(l => l.Id == lineId,
                    cancellationToken)
                ?? throw Fail("سطر كشف البنك غير موجود.");
            if (line.Status == Plan4OwnersBankLineStatus.Matched)
                throw Fail("سطر مطابَق لا يُتجاهل — فك مطابقته أولًا بقرار موثق.");
            line.Status = Plan4OwnersBankLineStatus.Ignored;
            line.MatchNote = RequireText(
                reason, "سبب تجاهل سطر الكشف", 500);
            line.RowVersion++;
            line.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
        }

        // ===================== إقفال شهري =====================

        public async Task<IReadOnlyList<Plan4OwnersPeriodClose>>
            ListPeriodClosesAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersPeriodClose>()
                .AsNoTracking()
                .Where(p => p.AssociationId == plan4AssociationId)
                .OrderByDescending(p => p.Year)
                .ThenByDescending(p => p.Month)
                .ToListAsync(cancellationToken);
        }

        /// <summary>قائمة فحص إقفال شهر من وقائع محفوظة فعلية.</summary>
        public async Task<OwnersPeriodCloseChecklist>
            CloseChecklistAsync(
                long plan4AssociationId, int existingAssociationId,
                int year, int month,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            decimal bankDifference = 0m;
            int unmatched = 0;
            var accounts = await ListBankAccountsAsync(
                plan4AssociationId, cancellationToken);
            foreach (var account in accounts.Where(a => a.IsActive))
            {
                var result = await ReconcileBankAccountAsync(
                    account.Id, existingAssociationId,
                    persistMatches: false, cancellationToken);
                bankDifference += result.Difference;
                unmatched += result.UnmatchedStatementLines.Count;
            }
            var monthEnd = new DateOnly(year, month,
                DateTime.DaysInMonth(year, month));
            int overdueUnapproved = await _context
                .Set<Plan4OwnersVendorInvoice>().AsNoTracking()
                .CountAsync(i =>
                    i.AssociationId == plan4AssociationId
                    && i.Status
                        == Plan4OwnersVendorInvoiceStatus.Received
                    && i.DueDate <= monthEnd, cancellationToken);
            var budget = await GetBudgetAsync(
                plan4AssociationId, year, cancellationToken);
            return OwnersPeriodCloseLogic.BuildChecklist(
                year, month, bankDifference, unmatched,
                overdueUnapproved, budget != null,
                budget?.Status == Plan4OwnersBudgetStatus.Approved);
        }

        /// <summary>
        /// إقفال شهر بلقطة أرقام وبصمتها. بنود فحص غير
        /// مستوفاة تمنع الإقفال إلا بسبب تجاوز مكتوب يبقى
        /// معه. شهر مقفل أصلًا لا يُقفل مرتين؛ المعاد فتحه
        /// يُقفل من جديد بلقطة جديدة.
        /// </summary>
        public async Task<Plan4OwnersPeriodClose>
            ClosePeriodAsync(
                long plan4AssociationId, int existingAssociationId,
                int year, int month, string closedBy,
                string? overrideReason,
                OwnersPeriodCloseSnapshotInput snapshot,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (plan4AssociationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            var checklist = await CloseChecklistAsync(
                plan4AssociationId, existingAssociationId,
                year, month, cancellationToken);
            if (!checklist.CanCloseWithoutOverride
                && string.IsNullOrWhiteSpace(overrideReason))
                throw Fail(
                    "قائمة فحص الإقفال غير مستوفاة: " +
                    string.Join("؛ ", checklist.Blockers.Select(
                        b => b.Title + " — " + b.Detail)) +
                    " استوفِها أو اكتب سبب تجاوز صريحًا.");
            var close = await _context.Set<Plan4OwnersPeriodClose>()
                .FirstOrDefaultAsync(p =>
                    p.AssociationId == plan4AssociationId
                    && p.Year == year && p.Month == month,
                    cancellationToken);
            if (close?.Status
                == Plan4OwnersPeriodCloseStatus.Closed)
                throw Fail($"شهر {month}/{year} مقفل أصلًا.");
            string snapshotText = snapshot.SnapshotText ?? string.Empty;
            string hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(
                    snapshotText))).ToLowerInvariant();
            if (close == null)
            {
                close = new Plan4OwnersPeriodClose
                {
                    AssociationId = plan4AssociationId,
                    Year = year,
                    Month = month,
                    CreatedAtUtc = DateTime.UtcNow
                };
                _context.Set<Plan4OwnersPeriodClose>().Add(close);
            }
            close.Status = Plan4OwnersPeriodCloseStatus.Closed;
            close.ClosedBy = RequireText(
                closedBy, "من أقفل الشهر", 200);
            close.ClosedAtUtc = DateTime.UtcNow;
            close.OverrideReason = Clean(overrideReason, 500);
            close.SnapshotText = snapshotText;
            close.SnapshotHash = hash;
            close.TotalCharged = snapshot.TotalCharged;
            close.TotalCollected = snapshot.TotalCollected;
            close.TotalExpenses = snapshot.TotalExpenses;
            close.FundBalance = snapshot.FundBalance;
            close.TotalArrears = snapshot.TotalArrears;
            close.RowVersion++;
            close.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return close;
        }

        public async Task<Plan4OwnersPeriodClose>
            ReopenPeriodAsync(
                long plan4AssociationId, int year, int month,
                string reopenedBy, string reason,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (plan4AssociationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var close = await _context.Set<Plan4OwnersPeriodClose>()
                .FirstOrDefaultAsync(p =>
                    p.AssociationId == plan4AssociationId
                    && p.Year == year && p.Month == month,
                    cancellationToken)
                ?? throw Fail($"شهر {month}/{year} غير مقفل أصلًا.");
            if (close.Status
                != Plan4OwnersPeriodCloseStatus.Closed)
                throw Fail($"شهر {month}/{year} معاد فتحه أصلًا.");
            close.Status = Plan4OwnersPeriodCloseStatus.Reopened;
            close.ReopenedBy = RequireText(
                reopenedBy, "من أعاد فتح الشهر", 200);
            close.ReopenReason = RequireText(
                reason, "سبب إعادة فتح الشهر", 500);
            close.ReopenedAtUtc = DateTime.UtcNow;
            close.RowVersion++;
            close.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            return close;
        }

        // ===================== مساعدات =====================

        private async Task<Plan4OwnersVendorInvoice>
            RequireInvoiceAsync(
                long invoiceId,
                CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersVendorInvoice>()
                .FirstOrDefaultAsync(i => i.Id == invoiceId,
                    cancellationToken)
            ?? throw Fail("فاتورة المورد غير موجودة.");

        private static void Touch(Plan4OwnersVendorInvoice invoice)
        {
            invoice.RowVersion++;
            invoice.UpdatedAtUtc = DateTime.UtcNow;
        }

        private static string RequireText(
            string? text, string label, int maxLength)
        {
            string cleaned = (text ?? string.Empty).Trim();
            if (cleaned.Length == 0)
                throw Fail(label + " مطلوب.");
            if (cleaned.Length > maxLength)
                throw Fail(
                    $"{label} أطول من {maxLength} حرفًا.");
            return cleaned;
        }

        private static string? Clean(string? text, int maxLength)
        {
            string cleaned = (text ?? string.Empty).Trim();
            if (cleaned.Length == 0) return null;
            return cleaned.Length <= maxLength
                ? cleaned : cleaned[..maxLength];
        }

        private static string Truncate(string text, int maxLength) =>
            text.Length <= maxLength ? text : text[..maxLength];

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }
}
