using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Text;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public sealed record MaterialReservationBalance(
        int ReservationId, string MaterialName, string Unit, string SupplierName,
        decimal ReservedQuantity, decimal ReservedRemaining, decimal Received,
        decimal SiteStock, decimal Consumed, decimal Waste, decimal Returned,
        decimal Cancelled, decimal ReservationValue, decimal PaidByClient,
        decimal PaidByOffice, decimal MoneyRemaining, decimal ExecutedValue,
        decimal OfficeReceivableUntilExecution)
    {
        public string Summary =>
            $"{MaterialName}: محجوز {ReservedRemaining:0.####} {Unit} | بالموقع {SiteStock:0.####} | منفذ {Consumed:0.####} | هالك {Waste:0.####}";
    }

    /// <summary>
    /// حجوزات خامات ومخزون موقع — مرحلة أولى خفيفة.
    /// الحجز والدفع والاستلام لا ينشئون تكلفة ولا أتعابًا؛
    /// التنفيذ في مرحلة وحده ينشئ مصروف موقع بقيمة المنفذ
    /// فيستحق أتعاب بند الحجز. دفع العميل مباشرة لا يدخل
    /// خزينة المكتب، ودفع المكتب نيابة يظهر مستحقًا حتى التنفيذ.
    /// </summary>
    public class MaterialReservationService
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectExpenseService _expenseService;

        public MaterialReservationService(AppDbContext context)
        {
            _context = context;
            _expenseService = new SiteProjectExpenseService(context);
        }

        public async Task<MaterialReservation> CreateReservationAsync(
            MaterialReservation reservation,
            MaterialReservationPayment? initialPayment = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (reservation.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            if (reservation.ReservedQuantity <= 0)
                throw new Exception("كمية الحجز يجب أن تكون أكبر من صفر");
            if (reservation.UnitPrice < 0)
                throw new Exception("سعر الحجز لا يكون سالبًا");
            if (string.IsNullOrWhiteSpace(reservation.MaterialName))
                throw new Exception("اسم الخامة مطلوب");
            if (string.IsNullOrWhiteSpace(reservation.Unit))
                throw new Exception("وحدة الخامة مطلوبة");
            var project = await _context.SiteProjects
                .FirstOrDefaultAsync(p => p.Id == reservation.SiteProjectId)
                ?? throw new Exception("المشروع غير موجود");
            if (!await _context.SuppliersOrContractors
                    .AnyAsync(s => s.ID == reservation.SupplierId))
                throw new Exception("المورد غير موجود");
            if (reservation.FeeItemId.HasValue)
            {
                var item = await _context.SupervisionFeeItems
                    .FirstOrDefaultAsync(i => i.Id == reservation.FeeItemId.Value);
                if (item == null || project.SupervisionContractId == null
                    || item.SupervisionContractId != project.SupervisionContractId.Value)
                    throw new Exception("بند الأتعاب لا يخص عقد إشراف هذا المشروع");
            }
            reservation.MaterialName = reservation.MaterialName.Trim();
            reservation.Unit = reservation.Unit.Trim();
            reservation.UpdatedAtUtc = DateTime.UtcNow;
            _context.MaterialReservations.Add(reservation);
            await _context.SaveChangesAsync();
            if (initialPayment != null && initialPayment.Amount > 0)
            {
                initialPayment.MaterialReservationId = reservation.Id;
                await AddPaymentAsync(initialPayment);
            }
            return reservation;
        }

        public async Task<MaterialReservationPayment> AddPaymentAsync(
            MaterialReservationPayment payment)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (payment.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            if (payment.Amount <= 0)
                throw new Exception("مبلغ دفعة الحجز يجب أن يكون أكبر من صفر");
            if (!string.IsNullOrWhiteSpace(payment.ClientOperationId))
            {
                var existing = await _context.MaterialReservationPayments
                    .FirstOrDefaultAsync(p => p.ClientOperationId == payment.ClientOperationId);
                if (existing != null) return existing;
            }
            if (!await _context.MaterialReservations
                    .AnyAsync(r => r.Id == payment.MaterialReservationId))
                throw new Exception("الحجز غير موجود");
            payment.UpdatedAtUtc = DateTime.UtcNow;
            _context.MaterialReservationPayments.Add(payment);
            await _context.SaveChangesAsync();
            return payment;
        }

        public async Task<MaterialReservationBalance> GetBalanceAsync(int reservationId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (reservationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            var r = await _context.MaterialReservations
                .Include(x => x.Supplier).Include(x => x.Payments)
                .Include(x => x.Movements)
                .FirstOrDefaultAsync(x => x.Id == reservationId)
                ?? throw new Exception("الحجز غير موجود");
            return ToBalance(r);
        }

        public async Task<List<MaterialReservationBalance>> GetProjectBalancesAsync(int projectId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            var rows = await _context.MaterialReservations
                .Include(x => x.Supplier).Include(x => x.Payments)
                .Include(x => x.Movements)
                .Where(x => x.SiteProjectId == projectId)
                .OrderBy(x => x.MaterialName).ThenBy(x => x.Date)
                .ToListAsync();
            return rows.Select(ToBalance).ToList();
        }

        public static MaterialReservationBalance ToBalance(MaterialReservation r)
        {
            decimal Sum(MaterialMovementType t) => r.Movements
                .Where(m => m.Type == t).Sum(m => m.Quantity);
            var received = Sum(MaterialMovementType.Receipt);
            var consumed = Sum(MaterialMovementType.Consumption);
            var waste = Sum(MaterialMovementType.Waste);
            var returned = Sum(MaterialMovementType.ReturnToSupplier);
            var cancelled = Sum(MaterialMovementType.CancelReservation);
            var paidClient = r.Payments
                .Where(p => p.Payer == MaterialReservationPayer.ClientDirect)
                .Sum(p => p.Amount);
            var paidOffice = r.Payments
                .Where(p => p.Payer == MaterialReservationPayer.OfficeOnBehalf)
                .Sum(p => p.Amount);
            var executedValue = r.Movements
                .Where(m => m.Type == MaterialMovementType.Consumption)
                .Sum(m => Math.Round(m.Quantity * m.UnitPrice, 2, MidpointRounding.AwayFromZero));
            var value = Math.Round(r.ReservedQuantity * r.UnitPrice, 2, MidpointRounding.AwayFromZero);
            return new MaterialReservationBalance(
                r.Id, r.MaterialName, r.Unit, r.Supplier?.Name ?? "",
                r.ReservedQuantity,
                r.ReservedQuantity - received + returned - cancelled,
                received, received - consumed - waste - returned,
                consumed, waste, returned, cancelled, value,
                paidClient, paidOffice, value - paidClient - paidOffice,
                executedValue, Math.Max(0m, paidOffice - executedValue));
        }

        public Task<MaterialMovement> ReceiveAsync(
            int reservationId, decimal quantity, DateTime date,
            decimal? unitPrice = null, string? receiptPhotoPath = null,
            string? notes = null, bool allowOverReservation = false,
            string? clientOperationId = null)
            => AddMovementAsync(reservationId, MaterialMovementType.Receipt,
                quantity, date, unitPrice, null, receiptPhotoPath, notes,
                allowOverReservation, clientOperationId);

        public async Task<MaterialMovement> ConsumeAsync(
            int reservationId, int stageId, decimal quantity, DateTime date,
            decimal? unitPrice = null, string? notes = null,
            bool allowOverSiteStock = false, string? clientOperationId = null,
            SiteExpensePaidBy? paidBy = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (reservationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var existing = await ExistingMovementAsync(clientOperationId);
            if (existing != null) return existing;
            var reservation = await LoadReservationAsync(reservationId);
            var balance = ToBalance(reservation);
            ValidateQuantity(quantity);
            if (quantity > balance.SiteStock && !allowOverSiteStock)
                throw new Exception(
                    $"الكمية المنفذة {quantity:0.####} أكبر من مخزون الموقع {balance.SiteStock:0.####} {reservation.Unit} — أكّد التجاوز صراحة إن كان مقصودًا");
            var stage = await ValidateStageAsync(reservation, stageId);
            var price = unitPrice ?? reservation.UnitPrice;
            if (price < 0) throw new Exception("سعر التنفيذ لا يكون سالبًا");
            var amount = Math.Round(quantity * price, 2, MidpointRounding.AwayFromZero);
            if (amount <= 0)
                throw new Exception("قيمة المنفذ يجب أن تكون أكبر من صفر لاحتساب التكلفة والأتعاب");

            await using var tx = await _context.Database.BeginTransactionAsync();
            var movement = new MaterialMovement
            {
                MaterialReservationId = reservationId,
                Type = MaterialMovementType.Consumption,
                Date = date, Quantity = quantity, UnitPrice = price,
                StageId = stageId, Notes = notes,
                ClientOperationId = clientOperationId,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _context.MaterialMovements.Add(movement);
            await _context.SaveChangesAsync();

            var derivedPaidBy = paidBy ?? (balance.PaidByOffice > 0 && balance.PaidByClient == 0
                ? SiteExpensePaidBy.Office : SiteExpensePaidBy.ClientDirect);
            var expense = await _expenseService.CreateExpenseAsync(new SiteProjectExpense
            {
                SiteProjectId = reservation.SiteProjectId,
                StageId = stageId,
                Date = date,
                Description = $"تنفيذ {reservation.MaterialName} {quantity:0.####} {reservation.Unit} من حجز {reservation.Supplier?.Name} — مرحلة {stage.StageName}",
                Category = "خامات",
                ExpenseKind = SiteExpenseKind.ProjectCost,
                FeeItemId = reservation.FeeItemId,
                IncludeInFeeBase = true,
                PaidBy = derivedPaidBy,
                Amount = amount,
                Notes = "منفذ من مخزون موقع؛ الأتعاب على قيمة المنفذ فقط، لا الحجز أو الاستلام أو الباقي بالموقع."
            });
            movement.SiteProjectExpenseId = expense.Id;
            movement.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
            return movement;
        }

        /// <summary>خرسانة جاهزة: استلام وصب لمرحلة في خطوة واحدة بلا مخزون طويل.</summary>
        public async Task<(MaterialMovement Receipt, MaterialMovement Consumption)>
            ReceiveAndConsumeAsync(
                int reservationId, int stageId, decimal quantity, DateTime date,
                decimal? unitPrice = null, string? receiptPhotoPath = null,
                string? notes = null, bool allowOverReservation = false,
                string? clientOperationId = null)
        {
            var receipt = await ReceiveAsync(reservationId, quantity, date,
                unitPrice, receiptPhotoPath, notes, allowOverReservation,
                clientOperationId == null ? null : clientOperationId + ":receipt");
            var consumption = await ConsumeAsync(reservationId, stageId,
                quantity, date, unitPrice, notes, false,
                clientOperationId == null ? null : clientOperationId + ":consume");
            return (receipt, consumption);
        }

        public Task<MaterialMovement> WasteAsync(
            int reservationId, decimal quantity, DateTime date,
            string? notes = null, bool allowOverSiteStock = false,
            string? clientOperationId = null)
            => AddMovementAsync(reservationId, MaterialMovementType.Waste,
                quantity, date, null, null, null, notes,
                allowOverSiteStock, clientOperationId);

        public Task<MaterialMovement> ReturnToSupplierAsync(
            int reservationId, decimal quantity, DateTime date,
            string? notes = null, bool allowOverSiteStock = false,
            string? clientOperationId = null)
            => AddMovementAsync(reservationId, MaterialMovementType.ReturnToSupplier,
                quantity, date, null, null, null, notes,
                allowOverSiteStock, clientOperationId);

        private async Task<MaterialMovement> AddMovementAsync(
            int reservationId, MaterialMovementType type, decimal quantity,
            DateTime date, decimal? unitPrice, int? stageId,
            string? receiptPhotoPath, string? notes, bool allowOver,
            string? clientOperationId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (reservationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var existing = await ExistingMovementAsync(clientOperationId);
            if (existing != null) return existing;
            ValidateQuantity(quantity);
            var reservation = await LoadReservationAsync(reservationId);
            var balance = ToBalance(reservation);
            if (type == MaterialMovementType.Receipt
                && quantity > balance.ReservedRemaining && !allowOver)
                throw new Exception(
                    $"الكمية المستلمة {quantity:0.####} أكبر من باقي الحجز {balance.ReservedRemaining:0.####} {reservation.Unit} — أكّد التجاوز صراحة إن كان مقصودًا");
            if ((type == MaterialMovementType.Waste
                    || type == MaterialMovementType.ReturnToSupplier)
                && quantity > balance.SiteStock && !allowOver)
                throw new Exception(
                    $"الكمية {quantity:0.####} أكبر من مخزون الموقع {balance.SiteStock:0.####} {reservation.Unit} — أكّد التجاوز صراحة إن كان مقصودًا");
            var price = unitPrice ?? reservation.UnitPrice;
            if (price < 0) throw new Exception("السعر لا يكون سالبًا");
            var movement = new MaterialMovement
            {
                MaterialReservationId = reservationId, Type = type,
                Date = date, Quantity = quantity, UnitPrice = price,
                StageId = stageId, ReceiptPhotoPath = receiptPhotoPath,
                Notes = notes, ClientOperationId = clientOperationId,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _context.MaterialMovements.Add(movement);
            await _context.SaveChangesAsync();
            return movement;
        }

        public async Task<string> BuildProjectReportAsync(int projectId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "material-reservation",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View);
            var project = await _context.SiteProjects.Include(p => p.Client)
                .FirstOrDefaultAsync(p => p.Id == projectId)
                ?? throw new Exception("المشروع غير موجود");
            var balances = await GetProjectBalancesAsync(projectId);
            var sb = new StringBuilder();
            sb.AppendLine($"تقرير حجوزات الخامات ومخزون الموقع — {project.ProjectCode} {project.ProjectName}");
            sb.AppendLine($"العميل: {project.Client?.OwnerName}");
            sb.AppendLine("افتراضات: الأتعاب على المنفذ فقط؛ الهالك بلا أتعاب؛ دفع العميل مباشرة خارج خزينة المكتب؛ دفع المكتب نيابة مستحق حتى التنفيذ/التسوية.");
            sb.AppendLine();
            if (balances.Count == 0) sb.AppendLine("لا توجد حجوزات خامات لهذا المشروع.");
            foreach (var b in balances)
            {
                sb.AppendLine($"{b.MaterialName} ({b.Unit}) — {b.SupplierName}");
                sb.AppendLine($"  محجوز أصلًا {b.ReservedQuantity:0.####} | باقي عند المورد {b.ReservedRemaining:0.####} | مستلم {b.Received:0.####} | بالموقع {b.SiteStock:0.####} | منفذ {b.Consumed:0.####} | هالك {b.Waste:0.####} | مرتجع {b.Returned:0.####}");
                sb.AppendLine($"  قيمة الحجز {b.ReservationValue:N2} | دفع العميل {b.PaidByClient:N2} | دفع المكتب نيابة {b.PaidByOffice:N2} | باقي فلوس الحجز {b.MoneyRemaining:N2} | قيمة المنفذ {b.ExecutedValue:N2} | مستحق مكتب حتى التنفيذ {b.OfficeReceivableUntilExecution:N2}");
            }
            return sb.ToString();
        }

        private async Task<MaterialReservation> LoadReservationAsync(int id)
            => await _context.MaterialReservations
                .Include(r => r.Supplier).Include(r => r.Payments)
                .Include(r => r.Movements)
                .FirstOrDefaultAsync(r => r.Id == id)
               ?? throw new Exception("الحجز غير موجود");

        private async Task<MaterialMovement?> ExistingMovementAsync(string? operationId)
            => string.IsNullOrWhiteSpace(operationId) ? null
                : await _context.MaterialMovements
                    .FirstOrDefaultAsync(m => m.ClientOperationId == operationId);

        private async Task<SiteProjectStage> ValidateStageAsync(
            MaterialReservation reservation, int stageId)
        {
            var stage = await _context.SiteProjectStages
                .FirstOrDefaultAsync(s => s.Id == stageId)
                ?? throw new Exception("المرحلة غير موجودة");
            if (stage.ProjectId != reservation.SiteProjectId)
                throw new Exception("المرحلة لا تخص مشروع الحجز");
            if (await _context.SiteProjectStages.AnyAsync(s => s.ParentStageId == stageId))
                throw new Exception("التنفيذ يكون على مرحلة نهائية فقط");
            return stage;
        }

        private static void ValidateQuantity(decimal quantity)
        {
            if (quantity <= 0)
                throw new Exception("الكمية يجب أن تكون أكبر من صفر");
        }
    }
}
