using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عكس حركة مالية مسجلة بصف مقابل مرتبط بدل حذفها
    /// نهائيًا (نقطة Claude 2). المقابل: نفس النوع والطرف
    /// والروابط، مبلغ سالب مساوٍ للأصل (وعملة أصلية سالبة
    /// بسعر الصرف الأصلي نفسه حتى يتوازن الجنيه قرشًا
    /// بقرش)، بتاريخ يوم العكس — فأصل في شهر مقفل يُعكس
    /// في الفترة الحالية المفتوحة ولا يتغير تقرير المقفل،
    /// والحارس المركزي يرفض العكس نفسه إن كان يومه داخل
    /// فترة مقفلة/مبدئية بلا تسوية معتمدة. المجاميع
    /// القائمة (وارد−منصرف، إلى−من، مجموع دفعات فاتورة)
    /// تتوازن ذاتيًا بلا لمس مواقع الجمع، وإجماليات
    /// الوارد/المصروف لا تتضخم كصف مقابل بنوع معاكس.
    /// الأصل يبقى ظاهرًا موسومًا برقم عكسه وسببه ومنفّذه،
    /// والعكس موسوم بأصله؛ لا عكس مكرر (فحص هنا وفهرس
    /// فريد في القاعدة)، ولا عكس لعكس، ولا تعديل/حذف
    /// لأيٍّ منهما بعدها (الحارس المركزي). مرايا الخزينة
    /// المرتبطة بحركة عميل لا تُعكس تلقائيًا هنا: رابطها
    /// القائم (RelatedAccountId) لا يعرّف أصلًا بعينه
    /// بيقين، فعكسها قرار صريح منفصل حتى يُبنى رابط
    /// مرآة↔أصل صريح — لا تخمين في مال.
    /// </summary>
    public sealed class FinancialReversalService
    {
        private readonly AppDbContext _context;

        public FinancialReversalService(AppDbContext context)
            => _context = context;

        public Transaction ReverseTransaction(
            int id, string reason, string actor,
            DateTime? reversalDate = null)
        {
            var original = _context.Transactions
                .FirstOrDefault(t => t.ID == id)
                ?? throw NotFound("حركة عميل", id);
            Validate(original, reason, actor);
            var reversal = new Transaction
            {
                PaymentCode = ReversalCode(original.PaymentCode),
                Item = original.Item,
                Amount = -original.Amount,
                OriginalCurrency = original.OriginalCurrency,
                OriginalAmount = -original.OriginalAmount,
                ExchangeRateToEgp = original.ExchangeRateToEgp,
                Date = reversalDate ?? DateTime.Today,
                Notes = ReversalNote(original.Notes, id, reason),
                Type = original.Type,
                FromAccount = original.FromAccount,
                ToAccount = original.ToAccount,
                Operation = original.Operation,
                EmployeeId = original.EmployeeId,
                ClientId = original.ClientId,
                ProfessionalLicenseContractId =
                    original.ProfessionalLicenseContractId,
                PurchaseInvoiceId = original.PurchaseInvoiceId,
                SiteProjectExpenseId = original.SiteProjectExpenseId,
                SupervisionContractId = original.SupervisionContractId,
                ChangeOrderId = original.ChangeOrderId,
                PaymentStatus = original.PaymentStatus,
                IsArchived = false,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            return SaveReversal(original, reversal, reason, actor,
                r => r.ID);
        }

        public TreasuryTransaction ReverseTreasuryTransaction(
            int id, string reason, string actor,
            DateTime? reversalDate = null)
        {
            var original = _context.TreasuryTransactions
                .FirstOrDefault(t => t.Id == id)
                ?? throw NotFound("حركة خزينة", id);
            Validate(original, reason, actor);
            var reversal = new TreasuryTransaction
            {
                Type = original.Type,
                Date = reversalDate ?? DateTime.Today,
                Amount = -original.Amount,
                OriginalCurrency = original.OriginalCurrency,
                OriginalAmount = -original.OriginalAmount,
                ExchangeRateToEgp = original.ExchangeRateToEgp,
                FromAccount = original.FromAccount,
                ToAccount = original.ToAccount,
                Description = ReversalNote(
                    original.Description, id, reason),
                EmployeeId = original.EmployeeId,
                RelatedAccountId = original.RelatedAccountId,
                CreatedByUsername = actor.Trim(),
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            return SaveReversal(original, reversal, reason, actor,
                r => r.Id);
        }

        public SupplierPayment ReverseSupplierPayment(
            int id, string reason, string actor,
            DateTime? reversalDate = null)
        {
            var original = _context.SupplierPayments
                .FirstOrDefault(t => t.ID == id)
                ?? throw NotFound("دفعة مورد", id);
            Validate(original, reason, actor);
            var reversal = new SupplierPayment
            {
                SupplierOrContractorId =
                    original.SupplierOrContractorId,
                Amount = -original.Amount,
                PaymentDate = reversalDate ?? DateTime.Today,
                PaymentMethod = original.PaymentMethod,
                PurchaseInvoiceId = original.PurchaseInvoiceId,
                Notes = ReversalNote(original.Notes, id, reason),
                CustomerId = original.CustomerId,
                EmployeeId = original.EmployeeId,
                TransactionNumber =
                    ReversalCode(original.TransactionNumber),
                ContractId = original.ContractId,
                SupervisionItemId = original.SupervisionItemId,
                OfficeFeePercentage = original.OfficeFeePercentage,
                OfficeFeeAmount = -original.OfficeFeeAmount,
                DeductedFromClient = original.DeductedFromClient,
                CreatedDate = DateTime.Now,
                LastModifiedDate = DateTime.Now,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            return SaveReversal(original, reversal, reason, actor,
                r => r.ID);
        }

        public OfficeExpense ReverseOfficeExpense(
            int id, string reason, string actor,
            DateTime? reversalDate = null)
        {
            var original = _context.OfficeExpenses
                .FirstOrDefault(t => t.ID == id)
                ?? throw NotFound("مصروف مكتب", id);
            Validate(original, reason, actor);
            var reversal = new OfficeExpense
            {
                Description = original.Description,
                Amount = -original.Amount,
                Date = reversalDate ?? DateTime.Today,
                Notes = ReversalNote(original.Notes, id, reason),
                Category = original.Category,
                PaymentMethod = original.PaymentMethod,
                Receiver = original.Receiver,
                ExpenseType = original.ExpenseType,
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            return SaveReversal(original, reversal, reason, actor,
                r => r.ID);
        }

        // معاملة واحدة: إدراج المقابل (توليد مفتاحه) ثم
        // وسم الأصل به. فشل أي خطوة يراجع الكل، فلا مقابل
        // بلا وسم ولا وسم بلا مقابل.
        private T SaveReversal<T>(
            T original, T reversal, string reason, string actor,
            Func<T, int> idOf)
            where T : class, IReversibleFinancialEntry
        {
            var now = DateTime.UtcNow;
            reversal.ReversalOfId = idOf(original);
            reversal.ReversalReason = reason.Trim();
            reversal.ReversedAtUtc = now;
            reversal.ReversedByUsername = actor.Trim();

            using var tx = _context.Database.IsRelational()
                && _context.Database.CurrentTransaction == null
                ? _context.Database.BeginTransaction()
                : null;
            try
            {
                _context.Set<T>().Add(reversal);
                _context.SaveChanges();
                original.ReversedById = idOf(reversal);
                original.ReversalReason = reason.Trim();
                original.ReversedAtUtc = now;
                original.ReversedByUsername = actor.Trim();
                _context.SaveChanges();
                tx?.Commit();
                return reversal;
            }
            catch
            {
                tx?.Rollback();
                _context.DiscardPendingChanges();
                throw;
            }
        }

        private static void Validate(
            IReversibleFinancialEntry original,
            string reason, string actor)
        {
            if (PermissionService.CurrentRole.HasValue)
                PermissionService.RequireCurrentUser(
                    AppPermission.ReverseFinancialEntry);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(
                    "عكس حركة مالية يتطلب سببًا مكتوبًا يظهر في الكشف.");
            if (string.IsNullOrWhiteSpace(actor))
                throw new InvalidOperationException(
                    "عكس حركة مالية يتطلب منفّذًا معروفًا للتدقيق.");
            if (original.ReversalOfId != null)
                throw new InvalidOperationException(
                    "هذه الحركة صف عكس أصلًا — العكس لا يُعكس؛ " +
                    "التصحيح حركة جديدة صريحة.");
            if (original.ReversedById != null)
                throw new InvalidOperationException(
                    $"هذه الحركة معكوسة بالفعل بالحركة " +
                    $"{original.ReversedById} — لا عكس مكرر.");
        }

        private static InvalidOperationException NotFound(
            string what, int id)
            => new($"{what} رقم {id} غير موجودة.");

        private static string ReversalCode(string code)
        {
            string value = (code ?? string.Empty).Trim() + "-R";
            return value.Length <= 50 ? value : value[..50];
        }

        private static string ReversalNote(
            string? notes, int originalId, string reason)
        {
            string prefix = $"عكس للحركة {originalId}: {reason.Trim()}";
            return string.IsNullOrWhiteSpace(notes)
                ? prefix
                : prefix + " | " + notes.Trim();
        }
    }
}
