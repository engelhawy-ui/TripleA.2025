using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.OwnersUnion;

namespace SimpleAccountingAppNew.Services.OwnersUnion
{
    /// <summary>سطر مطالبة معروض: نصيب الوحدة ومسددها ومتبقيها وحالته.</summary>
    public sealed record OwnersLineView(
        int LineId, int ChargeId, string ChargeTitle, string? PeriodLabel,
        DateTime DueDate, int UnitId, string UnitCode, string? OwnerName,
        decimal Amount, decimal Paid, decimal Remaining, string Status);

    /// <summary>
    /// خدمة اتحاد الملاك على جداولها المستقلة فقط — لا قيد في
    /// معاملات العملاء ولا حركة خزينة ولا مرآة: سداد وحدة هنا
    /// لا يغيّر أي حساب قائم، وإن أراد المكتب إثباته محاسبيًا
    /// فذلك قيد مستقل بقراره في شاشاته القائمة.
    /// </summary>
    public sealed class OwnersUnionService
    {
        private readonly AppDbContext _context;

        public OwnersUnionService(AppDbContext context) =>
            _context = context;

        private static string? CurrentUsername =>
            CurrentUser.LoggedInUser?.Username;

        // ---------- الاتحادات ----------
        public Task<List<OwnersAssociation>> ListAssociationsAsync() =>
            _context.OwnersAssociations
                .OrderByDescending(a => a.IsActive)
                .ThenBy(a => a.Name)
                .ToListAsync();

        public async Task<OwnersAssociation> SaveAssociationAsync(
            OwnersAssociation association)
        {
            if (string.IsNullOrWhiteSpace(association.Name))
                throw new OwnersUnionException("اسم الاتحاد مطلوب.");
            if (!OwnersUnionConstants.Bases.Contains(association.DefaultBasis))
                throw new OwnersUnionException(
                    "أساس التوزيع الافتراضي يجب أن يكون «مساحة×معامل» أو «ثابت لكل وحدة».");
            association.Name = association.Name.Trim();
            if (association.Id == 0)
            {
                association.SyncId ??= Guid.NewGuid().ToString();
                association.CreatedAtUtc = DateTime.UtcNow;
                _context.OwnersAssociations.Add(association);
            }
            else
            {
                var existing = await _context.OwnersAssociations
                    .FindAsync(association.Id)
                    ?? throw new OwnersUnionException("الاتحاد غير موجود.");
                existing.Name = association.Name;
                existing.Address = association.Address;
                existing.City = association.City;
                existing.DefaultBasis = association.DefaultBasis;
                existing.Notes = association.Notes;
                existing.IsActive = association.IsActive;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                association = existing;
            }
            await _context.SaveChangesAsync();
            return association;
        }

        // ---------- الوحدات ----------
        public Task<List<OwnersUnit>> ListUnitsAsync(int associationId) =>
            _context.OwnersUnits
                .Where(u => u.AssociationId == associationId)
                .OrderBy(u => u.UnitCode)
                .ToListAsync();

        public async Task<OwnersUnit> SaveUnitAsync(OwnersUnit unit)
        {
            if (string.IsNullOrWhiteSpace(unit.UnitCode))
                throw new OwnersUnionException("رقم/كود الوحدة مطلوب.");
            if (unit.AreaSqm < 0)
                throw new OwnersUnionException("مساحة الوحدة لا تكون سالبة.");
            if (unit.Coefficient < 0)
                throw new OwnersUnionException("معامل الوحدة لا يكون سالبًا.");
            if (unit.SalePrice is < 0)
                throw new OwnersUnionException("سعر بيع الوحدة لا يكون سالبًا.");
            if (!OwnersUnionConstants.UnitStatuses.Contains(unit.Status))
                throw new OwnersUnionException(
                    $"حالة وحدة غير معروفة: {unit.Status}.");
            unit.UnitCode = unit.UnitCode.Trim();
            bool duplicate = await _context.OwnersUnits.AnyAsync(u =>
                u.AssociationId == unit.AssociationId
                && u.UnitCode == unit.UnitCode
                && u.Id != unit.Id);
            if (duplicate)
                throw new OwnersUnionException(
                    $"توجد وحدة بنفس الكود «{unit.UnitCode}» في هذا الاتحاد.");

            if (unit.Id == 0)
            {
                unit.SyncId ??= Guid.NewGuid().ToString();
                unit.CreatedAtUtc = DateTime.UtcNow;
                _context.OwnersUnits.Add(unit);
            }
            else
            {
                var existing = await _context.OwnersUnits.FindAsync(unit.Id)
                    ?? throw new OwnersUnionException("الوحدة غير موجودة.");
                existing.UnitCode = unit.UnitCode;
                existing.Floor = unit.Floor;
                existing.AreaSqm = unit.AreaSqm;
                existing.Coefficient = unit.Coefficient;
                existing.OwnerName = unit.OwnerName;
                existing.OwnerPhone = unit.OwnerPhone;
                existing.SalePrice = unit.SalePrice;
                existing.Status = unit.Status;
                existing.ParticipatesInCharges = unit.ParticipatesInCharges;
                existing.Notes = unit.Notes;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                unit = existing;
            }
            await _context.SaveChangesAsync();
            return unit;
        }

        /// <summary>
        /// حذف وحدة بلا أي مطالبات فقط؛ وحدة عليها أسطر مطالبات
        /// تاريخها المالي لا يُمسح — تُستثنى من المشاركة بدلًا من ذلك.
        /// </summary>
        public async Task DeleteUnitAsync(int unitId)
        {
            var unit = await _context.OwnersUnits.FindAsync(unitId)
                ?? throw new OwnersUnionException("الوحدة غير موجودة.");
            if (await _context.OwnersChargeLines
                    .AnyAsync(l => l.UnitId == unitId))
                throw new OwnersUnionException(
                    "الوحدة عليها مطالبات صادرة فلا تُحذف حتى لا يضيع " +
                    "تاريخها؛ استثنِها من المشاركة في المطالبات بدلًا من حذفها.");
            _context.OwnersUnits.Remove(unit);
            await _context.SaveChangesAsync();
        }

        // ---------- المطالبات والأقساط ----------
        /// <summary>
        /// إصدار مطالبة/قسط: توزيع فوري مجمد على الوحدات
        /// المشاركة بأساسها، في حفظ واحد — لا مطالبة بلا أسطر
        /// ولا أسطر بلا مطالبة.
        /// </summary>
        public async Task<OwnersCharge> IssueChargeAsync(
            int associationId, string title, string? periodLabel,
            decimal totalAmount, string basis, DateTime dueDate)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new OwnersUnionException("عنوان المطالبة/القسط مطلوب.");
            var association = await _context.OwnersAssociations
                .FindAsync(associationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            if (!association.IsActive)
                throw new OwnersUnionException(
                    "الاتحاد غير نشط — فعّله قبل إصدار مطالبات جديدة.");
            var units = await ListUnitsAsync(associationId);
            var shares = OwnersUnionLogic.Distribute(
                totalAmount, basis, units);

            var charge = new OwnersCharge
            {
                AssociationId = associationId,
                Title = title.Trim(),
                PeriodLabel = string.IsNullOrWhiteSpace(periodLabel)
                    ? null : periodLabel.Trim(),
                TotalAmount = OwnersUnionLogic.RoundMoney(totalAmount),
                Basis = basis,
                DueDate = dueDate.Date,
                Status = OwnersUnionConstants.ChargeIssued,
                IssuedByUser = CurrentUsername,
                IssuedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString(),
                Lines = shares.Select(s => new OwnersChargeLine
                {
                    UnitId = s.UnitId,
                    WeightSnapshot = s.Weight,
                    AreaSnapshot = s.AreaSqm,
                    Amount = s.Amount
                }).ToList()
            };
            _context.OwnersCharges.Add(charge);
            await _context.SaveChangesAsync();
            return charge;
        }

        /// <summary>
        /// إلغاء مطالبة لم يُسدد منها شيء، بسبب مكتوب. مطالبة
        /// عليها سداد لا تُلغى صامتًا فوق فلوس دخلت.
        /// </summary>
        public async Task CancelChargeAsync(int chargeId, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new OwnersUnionException(
                    "سبب إلغاء المطالبة مطلوب ويُحفظ معها.");
            var charge = await _context.OwnersCharges
                .Include(c => c.Lines).ThenInclude(l => l.Payments)
                .FirstOrDefaultAsync(c => c.Id == chargeId)
                ?? throw new OwnersUnionException("المطالبة غير موجودة.");
            if (charge.Status == OwnersUnionConstants.ChargeCancelled)
                throw new OwnersUnionException("المطالبة ملغاة أصلًا.");
            if (charge.Lines.Any(l => l.Payments.Count > 0))
                throw new OwnersUnionException(
                    "المطالبة عليها سدادات مسجلة فلا تُلغى؛ صحّح بسداد/تسوية " +
                    "موثقة بدلًا من محو مطالبة دُفع منها.");
            charge.Status = OwnersUnionConstants.ChargeCancelled;
            charge.CancelReason = reason.Trim();
            charge.CancelledAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        public async Task<List<OwnersCharge>> ListChargesAsync(
            int associationId) =>
            await _context.OwnersCharges
                .Include(c => c.Lines).ThenInclude(l => l.Unit)
                .Include(c => c.Lines).ThenInclude(l => l.Payments)
                .Where(c => c.AssociationId == associationId)
                .OrderByDescending(c => c.DueDate)
                .ThenByDescending(c => c.Id)
                .ToListAsync();

        /// <summary>أسطر مطالبة واحدة بمسدد كل وحدة ومتبقيها وحالتها.</summary>
        public async Task<List<OwnersLineView>> ChargeLinesAsync(
            int chargeId, DateTime? today = null)
        {
            var charge = await _context.OwnersCharges
                .Include(c => c.Lines).ThenInclude(l => l.Unit)
                .Include(c => c.Lines).ThenInclude(l => l.Payments)
                .FirstOrDefaultAsync(c => c.Id == chargeId)
                ?? throw new OwnersUnionException("المطالبة غير موجودة.");
            return ToViews(new[] { charge }, today ?? DateTime.Today);
        }

        /// <summary>كل أقساط وحدة واحدة بميعادها ومسددها (بيعًا وإدارة).</summary>
        public async Task<List<OwnersLineView>> UnitLinesAsync(
            int unitId, DateTime? today = null)
        {
            var charges = await _context.OwnersCharges
                .Include(c => c.Lines).ThenInclude(l => l.Unit)
                .Include(c => c.Lines).ThenInclude(l => l.Payments)
                .Where(c => c.Status == OwnersUnionConstants.ChargeIssued
                            && c.Lines.Any(l => l.UnitId == unitId))
                .OrderBy(c => c.DueDate)
                .ToListAsync();
            return ToViews(charges, today ?? DateTime.Today)
                .Where(v => v.UnitId == unitId).ToList();
        }

        private static List<OwnersLineView> ToViews(
            IEnumerable<OwnersCharge> charges, DateTime today) =>
            charges.SelectMany(c => c.Lines
                    .OrderBy(l => l.Unit.UnitCode, StringComparer.Ordinal)
                    .Select(l =>
                    {
                        decimal paid = OwnersUnionLogic.RoundMoney(
                            l.Payments.Sum(p => p.Amount));
                        return new OwnersLineView(
                            l.Id, c.Id, c.Title, c.PeriodLabel, c.DueDate,
                            l.UnitId, l.Unit.UnitCode, l.Unit.OwnerName,
                            l.Amount, paid,
                            OwnersUnionLogic.Remaining(l.Amount,
                                l.Payments.Select(p => p.Amount)),
                            c.Status == OwnersUnionConstants.ChargeCancelled
                                ? "ملغاة"
                                : OwnersUnionLogic.LineStatus(
                                    l.Amount, paid, c.DueDate, today));
                    }))
                .ToList();

        // ---------- السداد ----------
        /// <summary>
        /// تسجيل سداد وحدة على سطر مطالبة. لا سداد فوق المتبقي
        /// صامتًا (فائض وحدة لا يذوب في مطالبة أخرى بلا قرار)،
        /// ولا سداد على مطالبة ملغاة، ولا تاريخ مستقبلي.
        /// </summary>
        public async Task<OwnersPayment> RecordPaymentAsync(
            int chargeLineId, decimal amount, DateTime paidAt,
            string? method, string? reference, string? notes)
        {
            if (amount <= 0)
                throw new OwnersUnionException(
                    "مبلغ السداد يجب أن يكون أكبر من صفر.");
            if (paidAt.Date > DateTime.Today)
                throw new OwnersUnionException(
                    "تاريخ السداد في المستقبل — صحّح التاريخ.");
            var line = await _context.OwnersChargeLines
                .Include(l => l.Charge)
                .Include(l => l.Unit)
                .Include(l => l.Payments)
                .FirstOrDefaultAsync(l => l.Id == chargeLineId)
                ?? throw new OwnersUnionException("سطر المطالبة غير موجود.");
            if (line.Charge.Status == OwnersUnionConstants.ChargeCancelled)
                throw new OwnersUnionException(
                    "المطالبة ملغاة فلا يُسجَّل عليها سداد.");
            decimal remaining = OwnersUnionLogic.Remaining(
                line.Amount, line.Payments.Select(p => p.Amount));
            amount = OwnersUnionLogic.RoundMoney(amount);
            if (amount > remaining)
                throw new OwnersUnionException(
                    $"السداد أكبر من متبقي الوحدة «{line.Unit.UnitCode}» " +
                    $"على هذه المطالبة ({remaining:#,##0.00} جنيه). " +
                    "سجّل المتبقي فقط، والفائض قرار مستقل لا يُبتلع هنا.");

            var payment = new OwnersPayment
            {
                ChargeLineId = chargeLineId,
                Amount = amount,
                PaidAt = paidAt.Date,
                Method = string.IsNullOrWhiteSpace(method)
                    ? null : method.Trim(),
                Reference = string.IsNullOrWhiteSpace(reference)
                    ? null : reference.Trim(),
                Notes = string.IsNullOrWhiteSpace(notes)
                    ? null : notes.Trim(),
                RecordedByUser = CurrentUsername,
                CreatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            _context.OwnersPayments.Add(payment);
            await _context.SaveChangesAsync();
            return payment;
        }

        // ---------- البيان ----------
        public async Task<OwnersStatement> StatementAsync(
            int associationId, DateTime from, DateTime to,
            DateTime? today = null)
        {
            var association = await _context.OwnersAssociations
                .FindAsync(associationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            var units = await ListUnitsAsync(associationId);
            var charges = await ListChargesAsync(associationId);
            return OwnersUnionLogic.BuildStatement(
                association, units, charges, from, to,
                today ?? DateTime.Today);
        }
    }
}
