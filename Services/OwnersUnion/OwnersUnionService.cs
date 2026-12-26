using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.OwnersUnion;

namespace SimpleAccountingAppNew.Services.OwnersUnion
{
    /// <summary>نتيجة توليد فترات خطة رسوم: ما تولّد والاستحقاق التالي.</summary>
    public sealed record OwnersGenerationResult(
        int FeePlanId, string PlanTitle,
        IReadOnlyList<OwnersCharge> CreatedCharges,
        DateTime NextDueDate, bool HasMoreDue);

    /// <summary>
    /// نتيجة «إصدار المستحق» لاتحاد كله: خطط ولّدت وخطط تعذّر
    /// توليدها برسالتها العربية — خطة معطوبة لا توقف الباقي
    /// ولا تُبتلع صامتًا.
    /// </summary>
    public sealed record OwnersGenerateAllResult(
        IReadOnlyList<OwnersGenerationResult> Generated,
        IReadOnlyList<string> Errors)
    {
        public int CreatedCount =>
            Generated.Sum(g => g.CreatedCharges.Count);
    }

    /// <summary>
    /// خطة رسوم معروضة باستحقاقها التالي المشتق وعدد فتراتها
    /// المستحقة الآن ولم تُولَّد — الشاشة لا تحسب مواعيد بنفسها.
    /// </summary>
    public sealed record OwnersFeePlanView(
        int Id, string Title, decimal AmountPerPeriod, string Basis,
        string Frequency, DateTime FirstDueDate, DateTime NextDueDate,
        int GeneratedCount, int DueNowCount, bool IsActive,
        string? Notes)
    {
        public string ActiveText => IsActive ? "نشطة" : "موقوفة";
    }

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
            var charge = BuildCharge(associationId, null, title,
                periodLabel, totalAmount, basis, dueDate, units);
            _context.OwnersCharges.Add(charge);
            await _context.SaveChangesAsync();
            return charge;
        }

        /// <summary>
        /// بناء مطالبة موزعة مجمدة الأسطر دون حفظ — مسار واحد
        /// للمطالبة اليدوية وفترة خطة الرسوم حتى لا ينحرف
        /// التوزيع أو اللقطة بينهما.
        /// </summary>
        private static OwnersCharge BuildCharge(
            int associationId, int? feePlanId, string title,
            string? periodLabel, decimal totalAmount, string basis,
            DateTime dueDate, IReadOnlyList<OwnersUnit> units)
        {
            var shares = OwnersUnionLogic.Distribute(
                totalAmount, basis, units);
            return new OwnersCharge
            {
                AssociationId = associationId,
                FeePlanId = feePlanId,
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
            var expenses = await ListExpensesAsync(associationId);
            return OwnersUnionLogic.BuildStatement(
                association, units, charges, from, to,
                today ?? DateTime.Today, expenses);
        }

        // ---------- خطط الرسوم الدورية (خدمة مستمرة) ----------
        public Task<List<OwnersFeePlan>> ListFeePlansAsync(
            int associationId) =>
            _context.OwnersFeePlans
                .Where(f => f.AssociationId == associationId)
                .OrderByDescending(f => f.IsActive)
                .ThenBy(f => f.Title)
                .ToListAsync();

        /// <summary>خطط الاتحاد للعرض بمواعيدها المشتقة.</summary>
        public async Task<List<OwnersFeePlanView>>
            ListFeePlanViewsAsync(int associationId,
                DateTime? today = null)
        {
            var day = today ?? DateTime.Today;
            var plans = await ListFeePlansAsync(associationId);
            return plans.Select(f => new OwnersFeePlanView(
                f.Id, f.Title, f.AmountPerPeriod, f.Basis,
                f.Frequency, f.FirstDueDate.Date,
                OwnersUnionLogic.NextDueDate(f),
                f.GeneratedCount,
                f.IsActive
                    ? OwnersUnionLogic.DueOccurrences(f, day).Count
                    : 0,
                f.IsActive, f.Notes)).ToList();
        }

        /// <summary>
        /// حفظ خطة رسوم دورية. مبلغ/أساس/عنوان/تفعيل قابل
        /// للتعديل ويسري على الفترات القادمة فقط؛ الدورية وأول
        /// استحقاق بعد توليد فترات لا يتغيران (تغييرهما يعيد
        /// ترقيم الماضي ويولّد فترات مكررة أو يقفز فترات) —
        /// أوقف الخطة وافتح خطة جديدة بدلًا من ذلك. عدد
        /// الفترات المولَّدة لا يُكتب من خارج التوليد أبدًا.
        /// </summary>
        public async Task<OwnersFeePlan> SaveFeePlanAsync(
            OwnersFeePlan plan)
        {
            if (string.IsNullOrWhiteSpace(plan.Title))
                throw new OwnersUnionException(
                    "عنوان خطة الرسوم مطلوب (صيانة شهرية مثلًا).");
            if (plan.AmountPerPeriod <= 0)
                throw new OwnersUnionException(
                    "مبلغ رسوم الفترة يجب أن يكون أكبر من صفر.");
            if (!OwnersUnionConstants.Bases.Contains(plan.Basis))
                throw new OwnersUnionException(
                    "أساس توزيع الخطة يجب أن يكون «مساحة×معامل» أو «ثابت لكل وحدة».");
            // يرمي برسالة عربية عند دورية غير معروفة
            OwnersUnionLogic.FrequencyMonths(plan.Frequency);
            var association = await _context.OwnersAssociations
                .FindAsync(plan.AssociationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            plan.Title = plan.Title.Trim();
            plan.AmountPerPeriod =
                OwnersUnionLogic.RoundMoney(plan.AmountPerPeriod);
            plan.FirstDueDate = plan.FirstDueDate.Date;

            if (plan.Id == 0)
            {
                if (!association.IsActive)
                    throw new OwnersUnionException(
                        "الاتحاد غير نشط — فعّله قبل فتح خطط رسوم جديدة.");
                plan.GeneratedCount = 0;
                plan.SyncId ??= Guid.NewGuid().ToString();
                plan.CreatedAtUtc = DateTime.UtcNow;
                _context.OwnersFeePlans.Add(plan);
            }
            else
            {
                var existing = await _context.OwnersFeePlans
                    .FindAsync(plan.Id)
                    ?? throw new OwnersUnionException(
                        "خطة الرسوم غير موجودة.");
                if (existing.AssociationId != plan.AssociationId)
                    throw new OwnersUnionException(
                        "خطة الرسوم لا تُنقل بين الاتحادات.");
                if (existing.GeneratedCount > 0
                    && (existing.Frequency != plan.Frequency
                        || existing.FirstDueDate.Date
                            != plan.FirstDueDate))
                    throw new OwnersUnionException(
                        "الخطة ولّدت فترات فعلًا فلا تتغير دوريتها أو " +
                        "أول استحقاقها حتى لا تتكرر فترة أو تُقفز؛ " +
                        "أوقفها وافتح خطة جديدة بالمواعيد الصحيحة.");
                existing.Title = plan.Title;
                existing.AmountPerPeriod = plan.AmountPerPeriod;
                existing.Basis = plan.Basis;
                existing.Frequency = plan.Frequency;
                existing.FirstDueDate = plan.FirstDueDate;
                existing.IsActive = plan.IsActive;
                existing.Notes = plan.Notes;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                plan = existing;
            }
            await _context.SaveChangesAsync();
            return plan;
        }

        /// <summary>
        /// توليد فترات خطة مستحقة حتى تاريخ (اليوم افتراضيًا)
        /// في حفظ واحد: كل فترة مطالبة موزعة على الوحدات
        /// المشاركة وقت التوليد بأساس الخطة الحالي. فترة سبق
        /// توليدها (حتى لو أُلغيت مطالبتها) لا تتولد ثانية —
        /// الإلغاء قرار لا يُنقض صامتًا بإعادة إصدار، والقيد
        /// الفريد (خطة+استحقاق) حارس أخير. خطة موقوفة أو
        /// اتحاد غير نشط لا يولّد شيئًا.
        /// </summary>
        public async Task<OwnersGenerationResult>
            GenerateDueChargesAsync(int feePlanId,
                DateTime? upTo = null)
        {
            var plan = await _context.OwnersFeePlans
                .FindAsync(feePlanId)
                ?? throw new OwnersUnionException(
                    "خطة الرسوم غير موجودة.");
            var created = await BuildDueChargesAsync(
                plan, upTo ?? DateTime.Today);
            await _context.SaveChangesAsync();
            return new OwnersGenerationResult(plan.Id, plan.Title,
                created, OwnersUnionLogic.NextDueDate(plan),
                OwnersUnionLogic.NextDueDate(plan)
                    <= (upTo ?? DateTime.Today).Date);
        }

        /// <summary>
        /// «إصدار المستحق الآن» لاتحاد: كل خططه النشطة، كل خطة
        /// بحفظها المستقل حتى لا تُسقط خطة معطوبة (وحدة بمساحة
        /// صفر مثلًا) توليد باقي الخطط؛ أخطاؤها تُجمع وتُعرض.
        /// </summary>
        public async Task<OwnersGenerateAllResult>
            GenerateAllDueChargesAsync(int associationId,
                DateTime? upTo = null)
        {
            var plans = await ListFeePlansAsync(associationId);
            var generated = new List<OwnersGenerationResult>();
            var errors = new List<string>();
            foreach (var plan in plans.Where(f => f.IsActive))
            {
                try
                {
                    generated.Add(await GenerateDueChargesAsync(
                        plan.Id, upTo));
                }
                catch (OwnersUnionException ex)
                {
                    // فشل خطة قد يترك كيانات مضافة بلا حفظ في
                    // السياق؛ تُفصل حتى لا تُحفظ مع خطة تالية.
                    foreach (var entry in _context.ChangeTracker
                                 .Entries()
                                 .Where(e => e.State
                                     == EntityState.Added)
                                 .ToList())
                        entry.State = EntityState.Detached;
                    errors.Add($"«{plan.Title}»: {ex.Message}");
                }
            }
            return new OwnersGenerateAllResult(generated, errors);
        }

        private async Task<List<OwnersCharge>> BuildDueChargesAsync(
            OwnersFeePlan plan, DateTime upTo)
        {
            if (!plan.IsActive)
                throw new OwnersUnionException(
                    $"خطة «{plan.Title}» موقوفة فلا تولّد فترات جديدة؛ فعّلها أولًا إن كان الإيقاف خطأ.");
            var association = await _context.OwnersAssociations
                .FindAsync(plan.AssociationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            if (!association.IsActive)
                throw new OwnersUnionException(
                    "الاتحاد غير نشط — فعّله قبل توليد مطالبات جديدة.");

            var dueDates = OwnersUnionLogic.DueOccurrences(plan, upTo);
            var created = new List<OwnersCharge>();
            if (dueDates.Count == 0)
                return created;
            var units = await ListUnitsAsync(plan.AssociationId);
            // فترات موجودة فعلًا لهذه الخطة (من جهاز آخر أو
            // توليد سابق لم يتقدم عدّاده): لا إعادة توليد،
            // والعدّاد يتقدم فوقها فقط.
            var existingDates = (await _context.OwnersCharges
                    .Where(c => c.FeePlanId == plan.Id)
                    .Select(c => c.DueDate)
                    .ToListAsync())
                .Select(d => d.Date).ToHashSet();
            foreach (var dueDate in dueDates)
            {
                if (!existingDates.Contains(dueDate))
                {
                    var charge = BuildCharge(plan.AssociationId,
                        plan.Id, plan.Title,
                        OwnersUnionLogic.PeriodLabelOf(dueDate),
                        plan.AmountPerPeriod, plan.Basis, dueDate,
                        units);
                    _context.OwnersCharges.Add(charge);
                    created.Add(charge);
                }
                plan.GeneratedCount++;
            }
            plan.UpdatedAtUtc = DateTime.UtcNow;
            return created;
        }

        // ---------- مصروفات الاتحاد ----------
        public Task<List<OwnersExpense>> ListExpensesAsync(
            int associationId) =>
            _context.OwnersExpenses
                .Where(e => e.AssociationId == associationId)
                .OrderByDescending(e => e.ExpenseDate)
                .ThenByDescending(e => e.Id)
                .ToListAsync();

        /// <summary>
        /// تسجيل مصروف صندوق الاتحاد. مبلغ موجب وتاريخ غير
        /// مستقبلي وبند وعنوان صريحان — لا مصروف بلا سبب
        /// مكتوب يدخل رصيد الصندوق.
        /// </summary>
        public async Task<OwnersExpense> RecordExpenseAsync(
            int associationId, string category, string title,
            decimal amount, DateTime expenseDate, string? method,
            string? reference, string? notes)
        {
            if (string.IsNullOrWhiteSpace(category))
                throw new OwnersUnionException("بند المصروف مطلوب.");
            if (string.IsNullOrWhiteSpace(title))
                throw new OwnersUnionException(
                    "عنوان/سبب المصروف مطلوب ويُحفظ معه.");
            if (amount <= 0)
                throw new OwnersUnionException(
                    "مبلغ المصروف يجب أن يكون أكبر من صفر.");
            if (expenseDate.Date > DateTime.Today)
                throw new OwnersUnionException(
                    "تاريخ المصروف في المستقبل — صحّح التاريخ.");
            _ = await _context.OwnersAssociations
                    .FindAsync(associationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");

            var expense = new OwnersExpense
            {
                AssociationId = associationId,
                Category = category.Trim(),
                Title = title.Trim(),
                Amount = OwnersUnionLogic.RoundMoney(amount),
                ExpenseDate = expenseDate.Date,
                Method = string.IsNullOrWhiteSpace(method)
                    ? null : method.Trim(),
                Reference = string.IsNullOrWhiteSpace(reference)
                    ? null : reference.Trim(),
                Notes = string.IsNullOrWhiteSpace(notes)
                    ? null : notes.Trim(),
                Status = OwnersUnionConstants.ExpenseRecorded,
                RecordedByUser = CurrentUsername,
                CreatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            };
            _context.OwnersExpenses.Add(expense);
            await _context.SaveChangesAsync();
            return expense;
        }

        /// <summary>
        /// إلغاء مصروف بسبب مكتوب: الصف يبقى ظاهرًا خارج رصيد
        /// الصندوق والبيان، فلا مصروف يختفي من التاريخ.
        /// </summary>
        public async Task CancelExpenseAsync(
            int expenseId, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new OwnersUnionException(
                    "سبب إلغاء المصروف مطلوب ويُحفظ معه.");
            var expense = await _context.OwnersExpenses
                    .FindAsync(expenseId)
                ?? throw new OwnersUnionException(
                    "المصروف غير موجود.");
            if (expense.Status
                == OwnersUnionConstants.ExpenseCancelled)
                throw new OwnersUnionException("المصروف ملغي أصلًا.");
            expense.Status = OwnersUnionConstants.ExpenseCancelled;
            expense.CancelReason = reason.Trim();
            expense.CancelledAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // ---------- مواقف وتنبيهات وملخص ----------
        /// <summary>موقف كل وحدة: مسددها ومتأخراتها وأقرب استحقاق.</summary>
        public async Task<List<OwnersUnitBalance>> UnitBalancesAsync(
            int associationId, DateTime? today = null)
        {
            var units = await ListUnitsAsync(associationId);
            var charges = await ListChargesAsync(associationId);
            return OwnersUnionLogic.BuildUnitBalances(
                units, charges, today ?? DateTime.Today).ToList();
        }

        /// <summary>
        /// تنبيهات استحقاق الاتحاد (متأخر وقريب) مشتقة حية —
        /// نفس أرقام مواقف الوحدات والبيان، بلا جدول موازٍ.
        /// </summary>
        public async Task<List<OwnersDueAlert>> DueAlertsAsync(
            int associationId, DateTime? today = null,
            int upcomingDays = OwnersUnionLogic.DefaultUpcomingDays)
        {
            var association = await _context.OwnersAssociations
                    .FindAsync(associationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            var charges = await ListChargesAsync(associationId);
            return OwnersUnionLogic.BuildDueAlerts(
                association, charges, today ?? DateTime.Today,
                upcomingDays).ToList();
        }

        /// <summary>ملخص الاتحاد الكلي ورصيد صندوقه لشاشة الإدارة.</summary>
        public async Task<OwnersAssociationSummary> SummaryAsync(
            int associationId, DateTime? today = null)
        {
            var association = await _context.OwnersAssociations
                    .FindAsync(associationId)
                ?? throw new OwnersUnionException("الاتحاد غير موجود.");
            var units = await ListUnitsAsync(associationId);
            var charges = await ListChargesAsync(associationId);
            var expenses = await ListExpensesAsync(associationId);
            return OwnersUnionLogic.BuildSummary(
                association, units, charges, expenses,
                today ?? DateTime.Today);
        }
    }
}
