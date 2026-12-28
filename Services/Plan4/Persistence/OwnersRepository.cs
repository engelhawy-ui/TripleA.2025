using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// خطة 4 — موجة 3 (حفظ اتحاد الملاك): مستودع كيانات
    /// الصناديق والمطالبات والإيصالات والاجتماعات والصيانة
    /// (Models/Plan4/OwnersEntities) فوق أي DbContext يضمّها
    /// في نموذجه عبر <see cref="Plan4OwnersModelConfiguration"/>.
    ///
    /// حدود الموجة: لا لمس AppDbContext ولا Migration ولا أي
    /// ملف مشترك هنا. التوصيل اللاحق سطر واحد في
    /// OnModelCreating + ترحيل إضافي، وعندها يعمل هذا
    /// المستودع على AppDbContext نفسه بلا تغيير لأنه يخاطب
    /// DbContext العام وSet&lt;T&gt; فقط.
    ///
    /// عقد وحدة العمل: Add* تُجهّز (Stage) ولا تحفظ؛ الحفظ
    /// صراحة بـ <see cref="OwnersRepository.SaveChangesAsync"/>
    /// فيدخل الإيصال وتخصيصاته معاملة واحدة. فحوص التكرار
    /// ترى المحفوظ والمُجهّز محليًا معًا، أما فحوص الرصيد
    /// (مصروف/تحويل/رد/عكس) فتقرأ الصفوف المحفوظة فقط —
    /// احفظ الإيصالات المُجهّزة قبل أي حركة تعتمد رصيدها.
    /// منطق الإصدار نفسه (توزيع أقدم مطالبة، ترقيم متزامن)
    /// يبقى في OwnersUnionFundLedger/جدول الترقيم؛ هذا
    /// المستودع يحفظ النتيجة ويحرس ثوابتها عند الكتابة حتى
    /// قبل أن تفرضها قيود القاعدة فعليًا.
    /// </summary>
    public sealed class OwnersRepositoryException
        : InvalidOperationException
    {
        public OwnersRepositoryException(string message)
            : base(message) { }
    }

    /// <summary>
    /// موقف مطالبة مشتق من تخصيصاتها القائمة: المخصص
    /// والمتبقي والحالة لا تُخزن (مطابق OwnersClaimSnapshot).
    /// </summary>
    public sealed record OwnersClaimPosition(
        Plan4OwnersClaim Claim,
        decimal Allocated,
        decimal Remaining,
        OwnersClaimStatus Status);

    /// <summary>مستودع حفظ اتحاد الملاك (انظر عقد وحدة العمل أعلاه).</summary>
    public sealed class OwnersRepository
    {
        private readonly DbContext _context;
        private readonly Func<DateTime> _utcNow;

        public OwnersRepository(DbContext context,
            Func<DateTime>? utcNow = null)
        {
            _context = context
                ?? throw new ArgumentNullException(nameof(context));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>
        /// حفظ كل المُجهّز في معاملة DbContext الواحدة.
        /// مهمة 60: عضو المجلس عرض فقط — حفظ المستودع
        /// نفسه مرفوض له ولو جُهّزت تغييرات على السياق
        /// مباشرة، فلا كتابة من مسار تحميل/عرض.
        /// </summary>
        public Task<int> SaveChangesAsync(
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            return _context.SaveChangesAsync(cancellationToken);
        }

        // ===================== الاتحاد والوحدات والصناديق =====================

        public async Task<Plan4OwnersAssociation> AddAssociationAsync(
            Plan4OwnersAssociation association,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (association == null)
                throw new ArgumentNullException(nameof(association));
            if (association.CompanyId <= 0)
                throw Fail("نطاق الشركة (CompanyId) مطلوب للاتحاد.");
            association.AssociationKey = RequireText(
                association.AssociationKey, "مفتاح الاتحاد", 64);
            association.Name = RequireText(
                association.Name, "اسم الاتحاد", 200);
            association.ReceiptPrefix = RequireText(
                association.ReceiptPrefix, "بادئة رقم الإيصال", 12);
            if (association.FirstReceiptSequence < 1)
                throw Fail("أول رقم إيصال لا يقل عن 1.");
            if (await ExistsAsync<Plan4OwnersAssociation>(x =>
                    x.CompanyId == association.CompanyId &&
                    x.AssociationKey == association.AssociationKey,
                    association, cancellationToken))
                throw Fail(
                    $"مفتاح الاتحاد {association.AssociationKey} " +
                    "مستخدم أصلًا داخل الشركة.");
            StampNew(association);
            _context.Set<Plan4OwnersAssociation>().Add(association);
            return association;
        }

        public Task<Plan4OwnersAssociation?> GetAssociationAsync(
            long associationId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return _context.Set<Plan4OwnersAssociation>()
                .FirstOrDefaultAsync(x => x.Id == associationId,
                    cancellationToken);
        }

        public Task<Plan4OwnersAssociation?> FindAssociationAsync(
            long companyId, string associationKey,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4AssociationKey(
                associationKey);
            return _context.Set<Plan4OwnersAssociation>()
                .FirstOrDefaultAsync(x => x.CompanyId == companyId &&
                    x.AssociationKey == associationKey,
                    cancellationToken);
        }

        public async Task<Plan4OwnersUnit> AddUnitAsync(
            Plan4OwnersUnit unit,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (unit == null)
                throw new ArgumentNullException(nameof(unit));
            unit.UnitCode = RequireText(unit.UnitCode, "كود الوحدة", 64);
            unit.UnitLabel = Clean(unit.UnitLabel, "وصف الوحدة", 200);
            unit.OwnerName = Clean(unit.OwnerName, "اسم المالك", 200);
            unit.IneligibilityReason = Clean(unit.IneligibilityReason,
                "سبب عدم أهلية التصويت", 500);
            if (unit.VotingWeight < 0m ||
                unit.VotingWeight != Math.Round(unit.VotingWeight, 3))
                throw Fail("الوزن التصويتي لا يكون سالبًا " +
                           "وبثلاث خانات عشرية على الأكثر.");
            if (!unit.IsEligibleToVote &&
                unit.IneligibilityReason == null)
                throw Fail("حرمان الوحدة من التصويت يحتاج سببًا مكتوبًا.");
            await RequireAssociationAsync(unit.AssociationId,
                cancellationToken);
            if (await ExistsAsync<Plan4OwnersUnit>(x =>
                    x.AssociationId == unit.AssociationId &&
                    x.UnitCode == unit.UnitCode, unit, cancellationToken))
                throw Fail($"كود الوحدة {unit.UnitCode} مكرر " +
                           "داخل الاتحاد.");
            StampNew(unit);
            _context.Set<Plan4OwnersUnit>().Add(unit);
            return unit;
        }

        public async Task<IReadOnlyList<Plan4OwnersUnit>> ListUnitsAsync(
            long associationId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersUnit>()
                .Where(x => x.AssociationId == associationId)
                .OrderBy(x => x.UnitCode)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersFund> AddFundAsync(
            Plan4OwnersFund fund,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (fund == null)
                throw new ArgumentNullException(nameof(fund));
            RequireFundKind(fund.FundKind);
            RequireMoney(fund.OpeningBalance, "الرصيد الافتتاحي",
                allowZero: true, allowNegative: true);
            if (fund.FundKind != Plan4OwnersFundKind.Operating &&
                fund.OpeningBalance < 0m)
                throw Fail("الصندوق المقيّد (احتياطي/وديعة) " +
                           "لا يفتتح برصيد سالب.");
            await RequireAssociationAsync(fund.AssociationId,
                cancellationToken);
            if (await ExistsAsync<Plan4OwnersFund>(x =>
                    x.AssociationId == fund.AssociationId &&
                    x.FundKind == fund.FundKind, fund, cancellationToken))
                throw Fail("هذا الصندوق موجود أصلًا للاتحاد — " +
                           "صندوق واحد من كل نوع.");
            StampNew(fund);
            _context.Set<Plan4OwnersFund>().Add(fund);
            return fund;
        }

        public Task<Plan4OwnersFund?> GetFundAsync(
            long associationId, OwnersFundKind fundKind,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var kind = (Plan4OwnersFundKind)fundKind;
            return _context.Set<Plan4OwnersFund>().FirstOrDefaultAsync(
                x => x.AssociationId == associationId &&
                     x.FundKind == kind, cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersFund>> ListFundsAsync(
            long associationId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersFund>()
                .Where(x => x.AssociationId == associationId)
                .OrderBy(x => x.FundKind)
                .ToListAsync(cancellationToken);
        }

        // ===================== المطالبات =====================

        public async Task<Plan4OwnersClaim> AddClaimAsync(
            Plan4OwnersClaim claim,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (claim == null)
                throw new ArgumentNullException(nameof(claim));
            claim.ClaimId = RequireText(claim.ClaimId, "معرّف المطالبة", 64);
            claim.Title = RequireText(claim.Title, "عنوان المطالبة", 300);
            RequireFundKind(claim.FundKind);
            RequireMoney(claim.Amount, "مبلغ المطالبة");
            RequireDate(claim.DueDate, "تاريخ استحقاق المطالبة");
            RequireDate(claim.IssuedDate, "تاريخ إصدار المطالبة");
            claim.CancelReason = Clean(claim.CancelReason,
                "سبب إلغاء المطالبة", 500);
            if (claim.IsCancelled && claim.CancelReason == null)
                throw Fail("إلغاء المطالبة يحتاج سببًا مكتوبًا.");
            await RequireAssociationAsync(claim.AssociationId,
                cancellationToken);
            var unit = await RequireUnitAsync(claim.UnitId,
                cancellationToken);
            if (unit.AssociationId != claim.AssociationId)
                throw Fail("وحدة المطالبة ليست من اتحاد المطالبة نفسه.");
            if (await ExistsAsync<Plan4OwnersClaim>(x =>
                    x.AssociationId == claim.AssociationId &&
                    x.ClaimId == claim.ClaimId, claim, cancellationToken))
                throw Fail($"معرّف المطالبة {claim.ClaimId} مكرر " +
                           "داخل الاتحاد.");
            StampNew(claim);
            _context.Set<Plan4OwnersClaim>().Add(claim);
            return claim;
        }

        public Task<Plan4OwnersClaim?> FindClaimAsync(
            long associationId, string claimId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return _context.Set<Plan4OwnersClaim>().FirstOrDefaultAsync(
                x => x.AssociationId == associationId &&
                     x.ClaimId == claimId, cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersClaim>> ListClaimsAsync(
            long unitId, OwnersFundKind? fundKind = null,
            bool includeCancelled = false,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Unit(
                _context, unitId);
            var query = _context.Set<Plan4OwnersClaim>()
                .Where(x => x.UnitId == unitId);
            if (fundKind.HasValue)
            {
                var kind = (Plan4OwnersFundKind)fundKind.Value;
                query = query.Where(x => x.FundKind == kind);
            }
            if (!includeCancelled)
                query = query.Where(x => !x.IsCancelled);
            return await query.OrderBy(x => x.DueDate)
                .ThenBy(x => x.Id).ToListAsync(cancellationToken);
        }

        /// <summary>موقف مطالبة مشتق من تخصيصاتها القائمة.</summary>
        public async Task<OwnersClaimPosition> GetClaimPositionAsync(
            long claimRowId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Claim(
                _context, claimRowId);
            var claim = await _context.Set<Plan4OwnersClaim>()
                .FirstOrDefaultAsync(x => x.Id == claimRowId,
                    cancellationToken)
                ?? throw Fail($"المطالبة {claimRowId} غير موجودة.");
            var allocated = await _context
                .Set<Plan4OwnersReceiptAllocation>()
                .Where(x => x.ClaimId == claimRowId && !x.IsReversed)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken)
                ?? 0m;
            var remaining = claim.Amount - allocated;
            var status = claim.IsCancelled
                ? OwnersClaimStatus.Cancelled
                : remaining <= 0m ? OwnersClaimStatus.Paid
                : allocated > 0m ? OwnersClaimStatus.PartiallyPaid
                : OwnersClaimStatus.Open;
            return new OwnersClaimPosition(
                claim, allocated, remaining, status);
        }

        /// <summary>
        /// إلغاء مطالبة بسبب مكتوب؛ عليها سداد قائم فلا تُلغى
        /// قبل عكس إيصال السداد (نفس حارس منطق الصناديق).
        /// </summary>
        public async Task<Plan4OwnersClaim> CancelClaimAsync(
            long claimRowId, string reason,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            var position = await GetClaimPositionAsync(
                claimRowId, cancellationToken);
            var claim = position.Claim;
            if (claim.IsCancelled)
                throw Fail($"المطالبة {claim.ClaimId} ملغاة أصلًا.");
            if (position.Allocated > 0m)
                throw Fail($"المطالبة {claim.ClaimId} عليها سداد " +
                           "قائم فلا تُلغى — اعكس إيصال السداد أولًا.");
            claim.IsCancelled = true;
            claim.CancelReason = RequireText(
                reason, "سبب إلغاء المطالبة", 500);
            Touch(claim);
            return claim;
        }

        // ===================== الإيصالات والتخصيصات =====================

        /// <summary>
        /// تجهيز إيصال مع مجموعة تخصيصاته الكاملة كما أنتجها
        /// منطق الإصدار: نقد التخصيصات + الدفع المقدم الأصلي
        /// = مبلغ الإيصال، وتخصيصات الدفع المقدم = المطبق
        /// منه. أي نقص/زيادة يُرفض قبل الحفظ فلا إيصال ناقص
        /// التوزيع يدخل القاعدة.
        /// </summary>
        public async Task<Plan4OwnersReceipt> AddReceiptAsync(
            Plan4OwnersReceipt receipt,
            IReadOnlyCollection<Plan4OwnersReceiptAllocation> allocations,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (receipt == null)
                throw new ArgumentNullException(nameof(receipt));
            if (allocations == null)
                throw new ArgumentNullException(nameof(allocations));
            receipt.Number = RequireText(
                receipt.Number, "رقم الإيصال", 64);
            receipt.Method = Clean(receipt.Method, "طريقة التحصيل", 64);
            receipt.Reference = Clean(
                receipt.Reference, "مرجع الإيصال", 128);
            receipt.IdempotencyKey = Clean(receipt.IdempotencyKey,
                "مفتاح عدم تكرار الإيصال", 128);
            receipt.ReversalNumber = Clean(receipt.ReversalNumber,
                "رقم عكس الإيصال", 64);
            receipt.ReversalReason = Clean(receipt.ReversalReason,
                "سبب عكس الإيصال", 500);
            RequireFundKind(receipt.AdvanceFundKind);
            RequireMoney(receipt.Amount, "مبلغ الإيصال");
            RequireMoney(receipt.AdvanceOriginalAmount,
                "الدفع المقدم الأصلي", allowZero: true);
            RequireMoney(receipt.AdvanceAppliedAmount,
                "الدفع المقدم المطبق", allowZero: true);
            RequireMoney(receipt.AdvanceRefundedAmount,
                "الدفع المقدم المردود", allowZero: true);
            RequireDate(receipt.ReceiptDate, "تاريخ الإيصال");
            if (receipt.Sequence < 1 || receipt.ReceiptYear < 1)
                throw Fail("تسلسل الإيصال وسنته مطلوبان من الترقيم.");
            if (receipt.AdvanceOriginalAmount > receipt.Amount ||
                receipt.AdvanceAppliedAmount +
                    receipt.AdvanceRefundedAmount >
                    receipt.AdvanceOriginalAmount)
                throw Fail("مبالغ الدفع المقدم لا تتسق مع مبلغ الإيصال.");
            if (receipt.Status == Plan4OwnersReceiptStatus.Reversed)
            {
                if (receipt.ReversalNumber == null ||
                    receipt.ReversalDate == null ||
                    receipt.ReversalReason == null ||
                    receipt.ReversalDate < receipt.ReceiptDate)
                    throw Fail("الإيصال المعكوس يحتاج رقم عكس وتاريخًا " +
                               "لا يسبق الإيصال وسببًا مكتوبًا.");
            }
            else if (receipt.ReversalNumber != null)
                throw Fail("إيصال غير معكوس لا يحمل رقم عكس.");

            await RequireAssociationAsync(receipt.AssociationId,
                cancellationToken);
            var unit = await RequireUnitAsync(receipt.UnitId,
                cancellationToken);
            if (unit.AssociationId != receipt.AssociationId)
                throw Fail("وحدة الإيصال ليست من اتحاد الإيصال نفسه.");
            if (await ExistsAsync<Plan4OwnersReceipt>(x =>
                    x.Number == receipt.Number, receipt,
                    cancellationToken))
                throw Fail($"رقم الإيصال {receipt.Number} مستخدم " +
                           "أصلًا ولا يُعاد استخدامه أبدًا.");
            if (await ExistsAsync<Plan4OwnersReceipt>(x =>
                    x.AssociationId == receipt.AssociationId &&
                    x.ReceiptYear == receipt.ReceiptYear &&
                    x.Sequence == receipt.Sequence, receipt,
                    cancellationToken))
                throw Fail("تسلسل الإيصال في سنته مستخدم أصلًا " +
                           "داخل الاتحاد.");
            if (receipt.IdempotencyKey != null &&
                await ExistsAsync<Plan4OwnersReceipt>(x =>
                        x.AssociationId == receipt.AssociationId &&
                        x.IdempotencyKey == receipt.IdempotencyKey,
                        receipt, cancellationToken))
                throw Fail("مفتاح عدم تكرار الإيصال مستخدم أصلًا — " +
                           "هذا تحصيل مكرر لا إيصال جديد.");
            if (receipt.ReversalNumber != null &&
                await ExistsAsync<Plan4OwnersReceipt>(x =>
                        x.ReversalNumber == receipt.ReversalNumber,
                        receipt, cancellationToken))
                throw Fail($"رقم العكس {receipt.ReversalNumber} " +
                           "مستخدم أصلًا.");

            var seen = new HashSet<(long, Plan4OwnersAllocationSource)>();
            decimal cash = 0m, advanceApplied = 0m;
            foreach (var allocation in allocations)
            {
                ValidateAllocationShape(allocation);
                if (!seen.Add((allocation.ClaimId, allocation.Source)))
                    throw Fail("تخصيص مكرر لنفس المطالبة والمصدر " +
                               "داخل الإيصال الواحد.");
                var claim = await RequireClaimRowAsync(
                    allocation.ClaimId, cancellationToken);
                if (claim.AssociationId != receipt.AssociationId ||
                    claim.UnitId != receipt.UnitId)
                    throw Fail("تخصيص الإيصال لمطالبة وحدة أو " +
                               "اتحاد آخر غير وحدة الإيصال.");
                if (allocation.Source ==
                        Plan4OwnersAllocationSource.Advance &&
                    claim.FundKind != receipt.AdvanceFundKind)
                    throw Fail("الدفع المقدم لا يعبر صندوقًا آخر: " +
                               "صندوق المطالبة غير صندوق الدفع المقدم.");
                if (allocation.Source ==
                        Plan4OwnersAllocationSource.ReceiptCash)
                    cash += allocation.Amount;
                else
                    advanceApplied += allocation.Amount;
                allocation.Receipt = receipt;
            }
            if (cash + receipt.AdvanceOriginalAmount != receipt.Amount)
                throw Fail("نقد تخصيصات الإيصال + دفعه المقدم " +
                           "لا يساوي مبلغ الإيصال.");
            if (advanceApplied != receipt.AdvanceAppliedAmount)
                throw Fail("تخصيصات الدفع المقدم لا تساوي المطبق " +
                           "المسجل على الإيصال.");

            StampNew(receipt);
            _context.Set<Plan4OwnersReceipt>().Add(receipt);
            foreach (var allocation in allocations)
                _context.Set<Plan4OwnersReceiptAllocation>()
                    .Add(allocation);
            return receipt;
        }

        /// <summary>
        /// تطبيق دفع مقدم قائم على مطالبة لاحقة من وحدته
        /// وصندوقه فقط، فيزيد المطبق على الإيصال المصدر
        /// بنفس المبلغ (لا يعبر وحدة ولا صندوقًا أبدًا).
        /// </summary>
        public async Task<Plan4OwnersReceiptAllocation>
            ApplyAdvanceAsync(
                long receiptId, long claimRowId, decimal amount,
                DateOnly allocationDate,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            RequireMoney(amount, "مبلغ تطبيق الدفع المقدم");
            RequireDate(allocationDate, "تاريخ تطبيق الدفع المقدم");
            var receipt = await RequireReceiptAsync(
                receiptId, cancellationToken);
            if (receipt.Status == Plan4OwnersReceiptStatus.Reversed)
                throw Fail($"الإيصال {receipt.Number} معكوس فلا " +
                           "يُطبق دفعه المقدم.");
            var claim = await RequireClaimRowAsync(
                claimRowId, cancellationToken);
            if (claim.UnitId != receipt.UnitId ||
                claim.AssociationId != receipt.AssociationId)
                throw Fail("الدفع المقدم محفوظ لوحدته فقط.");
            if (claim.FundKind != receipt.AdvanceFundKind)
                throw Fail("الدفع المقدم محفوظ لصندوقه فقط.");
            if (claim.IsCancelled)
                throw Fail("لا تطبيق دفع مقدم على مطالبة ملغاة.");
            if (amount > receipt.AdvanceRemaining)
                throw Fail("المبلغ أكبر من الدفع المقدم المتبقي " +
                           $"{receipt.AdvanceRemaining:0.00}.");
            var position = await GetClaimPositionAsync(
                claimRowId, cancellationToken);
            if (amount > position.Remaining)
                throw Fail("المبلغ أكبر من متبقي المطالبة " +
                           $"{position.Remaining:0.00}.");
            var existing = await _context
                .Set<Plan4OwnersReceiptAllocation>()
                .FirstOrDefaultAsync(x => x.ReceiptId == receiptId &&
                    x.ClaimId == claimRowId &&
                    x.Source == Plan4OwnersAllocationSource.Advance,
                    cancellationToken);
            if (existing != null && !existing.IsReversed)
            {
                // صف واحد لكل (إيصال/مطالبة/مصدر): التطبيق
                // اللاحق يزيد الصف القائم لا يكرره.
                existing.Amount += amount;
                existing.AllocationDate = allocationDate;
                receipt.AdvanceAppliedAmount += amount;
                Touch(receipt);
                return existing;
            }
            var allocation = new Plan4OwnersReceiptAllocation
            {
                ReceiptId = receiptId,
                ClaimId = claimRowId,
                Amount = amount,
                Source = Plan4OwnersAllocationSource.Advance,
                AllocationDate = allocationDate
            };
            receipt.AdvanceAppliedAmount += amount;
            Touch(receipt);
            _context.Set<Plan4OwnersReceiptAllocation>().Add(allocation);
            return allocation;
        }

        /// <summary>
        /// عكس إيصال برقم عكس مستقل لا يُعاد استخدامه: كل
        /// تخصيصاته تُعكس وتبقى للتدقيق، والمطبق من دفعه
        /// المقدم يعود صفرًا. إيصال رُدّ من دفعه المقدم لا
        /// يُعكس، والعكس لا يُسلب صندوقًا مقيّدًا.
        /// </summary>
        public async Task<Plan4OwnersReceipt> ReverseReceiptAsync(
            long receiptId, string reversalNumber,
            DateOnly reversalDate, string reason,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            reversalNumber = RequireText(
                reversalNumber, "رقم عكس الإيصال", 64);
            reason = RequireText(reason, "سبب عكس الإيصال", 500);
            RequireDate(reversalDate, "تاريخ عكس الإيصال");
            var receipt = await RequireReceiptAsync(
                receiptId, cancellationToken);
            if (receipt.Status == Plan4OwnersReceiptStatus.Reversed)
                throw Fail($"الإيصال {receipt.Number} معكوس أصلًا " +
                           $"برقم {receipt.ReversalNumber}.");
            if (receipt.AdvanceRefundedAmount > 0m)
                throw Fail("رُدّ من الدفع المقدم لهذا الإيصال فلا " +
                           "يُعكس — الرد خرج لصاحبه فعلًا.");
            if (reversalDate < receipt.ReceiptDate)
                throw Fail("تاريخ العكس لا يسبق تاريخ الإيصال.");
            if (await ExistsAsync<Plan4OwnersReceipt>(x =>
                    x.ReversalNumber == reversalNumber, receipt,
                    cancellationToken))
                throw Fail($"رقم العكس {reversalNumber} مستخدم أصلًا.");

            var allocations = await _context
                .Set<Plan4OwnersReceiptAllocation>()
                .Where(x => x.ReceiptId == receiptId && !x.IsReversed)
                .ToListAsync(cancellationToken);

            // أثر العكس لكل صندوق: نقد التخصيصات المعكوسة
            // على صندوق مطالباتها + الدفع المقدم الأصلي على
            // صندوقه (مطابق OwnersUnionFundLedger.ReverseReceipt).
            var impact = new Dictionary<Plan4OwnersFundKind, decimal>();
            foreach (var allocation in allocations.Where(x =>
                         x.Source ==
                         Plan4OwnersAllocationSource.ReceiptCash))
            {
                var claim = await RequireClaimRowAsync(
                    allocation.ClaimId, cancellationToken);
                impact[claim.FundKind] =
                    impact.GetValueOrDefault(claim.FundKind) +
                    allocation.Amount;
            }
            if (receipt.AdvanceOriginalAmount > 0m)
                impact[receipt.AdvanceFundKind] =
                    impact.GetValueOrDefault(receipt.AdvanceFundKind) +
                    receipt.AdvanceOriginalAmount;
            foreach (var (kind, sum) in impact)
            {
                if (kind == Plan4OwnersFundKind.Operating)
                    continue;
                var balance = await ComputeFundBalanceAsync(
                    receipt.AssociationId, (OwnersFundKind)kind,
                    cancellationToken);
                if (balance.Balance - sum < 0m)
                    throw Fail("عكس هذا الإيصال يُسلب " +
                               $"{((OwnersFundKind)kind).ArabicName()} " +
                               "المقيّد فمرفوض.");
            }

            foreach (var allocation in allocations)
                allocation.IsReversed = true;
            receipt.AdvanceAppliedAmount = 0m;
            receipt.Status = Plan4OwnersReceiptStatus.Reversed;
            receipt.ReversalNumber = reversalNumber;
            receipt.ReversalDate = reversalDate;
            receipt.ReversalReason = reason;
            Touch(receipt);
            return receipt;
        }

        public Task<Plan4OwnersReceipt?> FindReceiptByNumberAsync(
            string number,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4ReceiptNumber(
                _context, number);
            return _context.Set<Plan4OwnersReceipt>()
                .FirstOrDefaultAsync(x => x.Number == number,
                    cancellationToken);
        }

        public Task<Plan4OwnersReceipt?> FindReceiptByIdempotencyKeyAsync(
            long associationId, string idempotencyKey,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return _context.Set<Plan4OwnersReceipt>().FirstOrDefaultAsync(
                x => x.AssociationId == associationId &&
                     x.IdempotencyKey == idempotencyKey,
                cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersReceipt>>
            ListReceiptsAsync(long unitId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Unit(
                _context, unitId);
            return await _context.Set<Plan4OwnersReceipt>()
                .Where(x => x.UnitId == unitId)
                .OrderBy(x => x.ReceiptDate).ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersReceiptAllocation>>
            ListAllocationsForClaimAsync(long claimRowId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Claim(
                _context, claimRowId);
            return await _context.Set<Plan4OwnersReceiptAllocation>()
                .Where(x => x.ClaimId == claimRowId)
                .OrderBy(x => x.AllocationDate).ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        // ===================== حركات الصناديق والرصيد =====================

        public async Task<Plan4OwnersFundExpense> AddFundExpenseAsync(
            Plan4OwnersFundExpense expense,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (expense == null)
                throw new ArgumentNullException(nameof(expense));
            RequireFundKind(expense.FundKind);
            RequireMoney(expense.Amount, "مبلغ مصروف الصندوق");
            RequireDate(expense.ExpenseDate, "تاريخ مصروف الصندوق");
            expense.Title = RequireText(
                expense.Title, "عنوان مصروف الصندوق", 300);
            expense.Reference = Clean(
                expense.Reference, "مرجع مصروف الصندوق", 128);
            if (expense.FundKind == Plan4OwnersFundKind.Deposit)
                throw Fail("الوديعة أمانة لا تُصرف مصروفًا — تخرج " +
                           "ردًّا لصاحبها فقط.");
            // مهمة 60: أتعاب الإدارة لا تُصرف مصروفًا عامًا؛
            // عبورها الوحيد جسر أتعاب الإدارة باعتماد وقيد
            // ظلي اتحاد×صندوق وسجل فريد لكل فترة.
            if (expense.Title.Contains("أتعاب إدارة")
                || expense.Title.Contains("اتعاب ادارة"))
                throw Fail(
                    "أتعاب إدارة الاتحاد لا تُسجل مصروف صندوق " +
                    "عامًا؛ استخدم جسر أتعاب الإدارة الوحيد " +
                    "في قسم الاتحاد باعتماد مسؤول/مدير.");
            await RequireAssociationAsync(expense.AssociationId,
                cancellationToken);
            if (expense.FundKind != Plan4OwnersFundKind.Operating)
            {
                var balance = await ComputeFundBalanceAsync(
                    expense.AssociationId,
                    (OwnersFundKind)expense.FundKind, cancellationToken);
                if (expense.Amount > balance.Balance)
                    throw Fail($"رصيد {balance.FundName} " +
                               $"{balance.Balance:0.00} لا يكفي " +
                               $"لمصروف {expense.Amount:0.00}.");
            }
            StampNew(expense);
            _context.Set<Plan4OwnersFundExpense>().Add(expense);
            return expense;
        }

        public async Task<Plan4OwnersFundTransfer> AddFundTransferAsync(
            Plan4OwnersFundTransfer transfer,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (transfer == null)
                throw new ArgumentNullException(nameof(transfer));
            RequireFundKind(transfer.FromFundKind);
            RequireFundKind(transfer.ToFundKind);
            RequireMoney(transfer.Amount, "مبلغ التحويل بين الصناديق");
            RequireDate(transfer.TransferDate, "تاريخ التحويل");
            transfer.Reason = RequireText(
                transfer.Reason, "سبب التحويل بين الصناديق", 500);
            if (transfer.FromFundKind == transfer.ToFundKind)
                throw Fail("التحويل من صندوق لنفسه لا معنى له.");
            if (transfer.FromFundKind == Plan4OwnersFundKind.Deposit)
                throw Fail("الوديعة أمانة لا تُحوَّل لصندوق آخر — " +
                           "تخرج ردًّا لصاحبها فقط.");
            await RequireAssociationAsync(transfer.AssociationId,
                cancellationToken);
            var balance = await ComputeFundBalanceAsync(
                transfer.AssociationId,
                (OwnersFundKind)transfer.FromFundKind, cancellationToken);
            if (transfer.Amount > balance.Balance)
                throw Fail($"رصيد {balance.FundName} " +
                           $"{balance.Balance:0.00} لا يكفي " +
                           $"لتحويل {transfer.Amount:0.00}.");
            StampNew(transfer);
            _context.Set<Plan4OwnersFundTransfer>().Add(transfer);
            return transfer;
        }

        /// <summary>
        /// رد دفع مقدم من مصادره (أقدم إيصال أولًا يرتّبه
        /// منطق الإصدار): مجموع الحصص = مبلغ الرد، وكل مصدر
        /// من وحدة الرد وصندوقه وغير معكوس وحصته لا تتجاوز
        /// متبقيه، فيزيد المردود على كل إيصال مصدر بنفس الحصة.
        /// </summary>
        public async Task<Plan4OwnersAdvanceRefund> AddAdvanceRefundAsync(
            Plan4OwnersAdvanceRefund refund,
            IReadOnlyCollection<Plan4OwnersAdvanceRefundSource> sources,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (refund == null)
                throw new ArgumentNullException(nameof(refund));
            if (sources == null)
                throw new ArgumentNullException(nameof(sources));
            RequireFundKind(refund.FundKind);
            RequireMoney(refund.Amount, "مبلغ رد الدفع المقدم");
            RequireDate(refund.RefundDate, "تاريخ رد الدفع المقدم");
            refund.Reason = RequireText(
                refund.Reason, "سبب رد الدفع المقدم", 500);
            if (sources.Count == 0)
                throw Fail("رد الدفع المقدم يحتاج مصدرًا واحدًا " +
                           "على الأقل من إيصالاته.");
            await RequireAssociationAsync(refund.AssociationId,
                cancellationToken);
            var unit = await RequireUnitAsync(refund.UnitId,
                cancellationToken);
            if (unit.AssociationId != refund.AssociationId)
                throw Fail("وحدة الرد ليست من اتحاد الرد نفسه.");
            var balance = await ComputeFundBalanceAsync(
                refund.AssociationId, (OwnersFundKind)refund.FundKind,
                cancellationToken);
            if (refund.Amount > balance.Balance)
                throw Fail($"رصيد {balance.FundName} " +
                           $"{balance.Balance:0.00} لا يكفي " +
                           $"لرد {refund.Amount:0.00}.");

            var sourceList = sources.ToList();
            var seen = new HashSet<long>();
            decimal total = 0m;
            var receipts = new List<Plan4OwnersReceipt>();
            foreach (var source in sourceList)
            {
                RequireMoney(source.Amount, "حصة مصدر الرد");
                if (!seen.Add(source.ReceiptId))
                    throw Fail("مصدر رد مكرر لنفس الإيصال.");
                var receipt = await RequireReceiptAsync(
                    source.ReceiptId, cancellationToken);
                if (receipt.AssociationId != refund.AssociationId ||
                    receipt.UnitId != refund.UnitId ||
                    receipt.AdvanceFundKind != refund.FundKind)
                    throw Fail("مصدر الرد من وحدة أو صندوق أو " +
                               "اتحاد آخر غير الرد.");
                if (receipt.Status ==
                        Plan4OwnersReceiptStatus.Reversed)
                    throw Fail($"الإيصال المصدر {receipt.Number} معكوس.");
                if (source.Amount > receipt.AdvanceRemaining)
                    throw Fail($"حصة الإيصال {receipt.Number} أكبر " +
                               "من دفعه المقدم المتبقي " +
                               $"{receipt.AdvanceRemaining:0.00}.");
                total += source.Amount;
                receipts.Add(receipt);
                source.Refund = refund;
            }
            if (total != refund.Amount)
                throw Fail("مجموع حصص مصادر الرد لا يساوي مبلغ الرد.");

            for (var i = 0; i < receipts.Count; i++)
            {
                receipts[i].AdvanceRefundedAmount +=
                    sourceList[i].Amount;
                Touch(receipts[i]);
            }
            StampNew(refund);
            _context.Set<Plan4OwnersAdvanceRefund>().Add(refund);
            foreach (var source in sources)
                _context.Set<Plan4OwnersAdvanceRefundSource>().Add(source);
            return refund;
        }

        /// <summary>
        /// رصيد صندوق مشتق بمكوناته كلها من الصفوف المحفوظة:
        /// افتتاحي + إيصالات − عكوس + تحويلات واردة − صادرة
        /// − مصروفات − ردود دفع مقدم. «إيصالات» الصندوق =
        /// نقد تخصيصات مطالباته + الدفع المقدم الأصلي له،
        /// و«عكوسه» نظيراهما المعكوسان (مطابق دفتر الصناديق).
        /// </summary>
        public async Task<OwnersFundBalance> ComputeFundBalanceAsync(
            long associationId, OwnersFundKind fundKind,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var kind = (Plan4OwnersFundKind)fundKind;
            RequireFundKind(kind);
            var fund = await GetFundAsync(
                associationId, fundKind, cancellationToken)
                ?? throw Fail(
                    $"صندوق {fundKind.ArabicName()} غير موجود " +
                    "للاتحاد — أنشئ الصناديق أولًا.");

            var cashAllocations = _context
                .Set<Plan4OwnersReceiptAllocation>()
                .Join(_context.Set<Plan4OwnersClaim>(),
                    a => a.ClaimId, c => c.Id, (a, c) => new { a, c })
                .Where(x => x.c.AssociationId == associationId &&
                            x.c.FundKind == kind &&
                            x.a.Source ==
                                Plan4OwnersAllocationSource.ReceiptCash);
            var cashIn = await cashAllocations
                .SumAsync(x => (decimal?)x.a.Amount, cancellationToken)
                ?? 0m;
            var cashReversed = await cashAllocations
                .Where(x => x.a.IsReversed)
                .SumAsync(x => (decimal?)x.a.Amount, cancellationToken)
                ?? 0m;
            var receipts = _context.Set<Plan4OwnersReceipt>()
                .Where(x => x.AssociationId == associationId &&
                            x.AdvanceFundKind == kind);
            var advanceIn = await receipts.SumAsync(
                x => (decimal?)x.AdvanceOriginalAmount,
                cancellationToken) ?? 0m;
            var advanceReversed = await receipts
                .Where(x => x.Status ==
                            Plan4OwnersReceiptStatus.Reversed)
                .SumAsync(x => (decimal?)x.AdvanceOriginalAmount,
                    cancellationToken) ?? 0m;
            var transfersIn = await _context
                .Set<Plan4OwnersFundTransfer>()
                .Where(x => x.AssociationId == associationId &&
                            x.ToFundKind == kind)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken)
                ?? 0m;
            var transfersOut = await _context
                .Set<Plan4OwnersFundTransfer>()
                .Where(x => x.AssociationId == associationId &&
                            x.FromFundKind == kind)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken)
                ?? 0m;
            var expensesOut = await _context
                .Set<Plan4OwnersFundExpense>()
                .Where(x => x.AssociationId == associationId &&
                            x.FundKind == kind)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken)
                ?? 0m;
            var refundsOut = await _context
                .Set<Plan4OwnersAdvanceRefund>()
                .Where(x => x.AssociationId == associationId &&
                            x.FundKind == kind)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken)
                ?? 0m;

            var receiptsIn = cashIn + advanceIn;
            var reversalsOut = cashReversed + advanceReversed;
            var balance = fund.OpeningBalance + receiptsIn
                - reversalsOut + transfersIn - transfersOut
                - expensesOut - refundsOut;
            return new OwnersFundBalance(fundKind, fund.OpeningBalance,
                receiptsIn, reversalsOut, transfersIn, transfersOut,
                expensesOut, refundsOut, balance);
        }

        public async Task<IReadOnlyList<OwnersFundBalance>>
            ListFundBalancesAsync(long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var funds = await ListFundsAsync(
                associationId, cancellationToken);
            var balances = new List<OwnersFundBalance>();
            foreach (var fund in funds)
                balances.Add(await ComputeFundBalanceAsync(
                    associationId, (OwnersFundKind)fund.FundKind,
                    cancellationToken));
            return balances;
        }

        // ===================== الاجتماعات والحوكمة =====================

        public async Task<Plan4OwnersQuorumRule> AddQuorumRuleAsync(
            Plan4OwnersQuorumRule rule,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (rule == null)
                throw new ArgumentNullException(nameof(rule));
            RequireFraction(rule.FirstCallFraction,
                "نسبة نصاب الدعوة الأولى");
            if (rule.SecondCallFraction.HasValue)
                RequireFraction(rule.SecondCallFraction.Value,
                    "نسبة نصاب الدعوة الثانية");
            if (!Enum.IsDefined(rule.Basis))
                throw Fail("أساس احتساب النصاب غير معروف.");
            if (rule.MinimumNoticeDays < 0 ||
                rule.MaxProxiesPerHolder < 0)
                throw Fail("مهلة الإخطار وسقف التوكيلات لا يكونان سالبين.");
            RequireDate(rule.EffectiveFrom, "تاريخ سريان قاعدة النصاب");
            await RequireAssociationAsync(rule.AssociationId,
                cancellationToken);
            if (await ExistsAsync<Plan4OwnersQuorumRule>(x =>
                    x.AssociationId == rule.AssociationId &&
                    x.EffectiveFrom == rule.EffectiveFrom, rule,
                    cancellationToken))
                throw Fail("قاعدة نصاب أخرى سارية من نفس التاريخ " +
                           "للاتحاد.");
            StampNew(rule);
            _context.Set<Plan4OwnersQuorumRule>().Add(rule);
            return rule;
        }

        /// <summary>أحدث قاعدة نصاب سارية في تاريخ الفحص.</summary>
        public Task<Plan4OwnersQuorumRule?> GetCurrentQuorumRuleAsync(
            long associationId, DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return _context.Set<Plan4OwnersQuorumRule>()
                .Where(x => x.AssociationId == associationId &&
                            x.EffectiveFrom <= asOf)
                .OrderByDescending(x => x.EffectiveFrom)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<Plan4OwnersMeeting> AddMeetingAsync(
            Plan4OwnersMeeting meeting,
            IReadOnlyCollection<Plan4OwnersMeetingAgendaItem>? agendaItems
                = null,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (meeting == null)
                throw new ArgumentNullException(nameof(meeting));
            meeting.Title = RequireText(
                meeting.Title, "عنوان الاجتماع", 300);
            meeting.ChairName = Clean(
                meeting.ChairName, "رئيس الاجتماع", 200);
            meeting.SecretaryName = Clean(
                meeting.SecretaryName, "أمين سر الاجتماع", 200);
            meeting.Location = Clean(meeting.Location, "مكان الاجتماع", 300);
            if (!Enum.IsDefined(meeting.Kind) ||
                !Enum.IsDefined(meeting.Status))
                throw Fail("نوع الاجتماع أو حالته غير معروف.");
            if (meeting.CallNumber < 1)
                throw Fail("رقم دعوة الاجتماع لا يقل عن 1.");
            if (meeting.ScheduledAtUtc == default)
                throw Fail("موعد الاجتماع مطلوب — لا موعد افتراضي صامت.");
            await RequireAssociationAsync(meeting.AssociationId,
                cancellationToken);
            if (meeting.QuorumRuleId.HasValue)
            {
                var rule = await _context.Set<Plan4OwnersQuorumRule>()
                    .FirstOrDefaultAsync(
                        x => x.Id == meeting.QuorumRuleId.Value,
                        cancellationToken)
                    ?? throw Fail("قاعدة نصاب الاجتماع غير موجودة.");
                if (rule.AssociationId != meeting.AssociationId)
                    throw Fail("قاعدة نصاب الاجتماع من اتحاد آخر.");
            }
            var orders = new HashSet<int>();
            if (agendaItems != null)
                foreach (var item in agendaItems)
                {
                    item.ItemText = RequireText(
                        item.ItemText, "بند جدول الأعمال", 1000);
                    if (item.SortOrder < 1 || !orders.Add(item.SortOrder))
                        throw Fail("ترتيب بنود جدول الأعمال يبدأ من 1 " +
                                   "بلا تكرار.");
                    item.Meeting = meeting;
                }
            StampNew(meeting);
            _context.Set<Plan4OwnersMeeting>().Add(meeting);
            if (agendaItems != null)
                foreach (var item in agendaItems)
                    _context.Set<Plan4OwnersMeetingAgendaItem>().Add(item);
            return meeting;
        }

        public async Task<IReadOnlyList<Plan4OwnersMeeting>>
            ListMeetingsAsync(long associationId,
                DateTime? fromUtc = null,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var query = _context.Set<Plan4OwnersMeeting>()
                .Where(x => x.AssociationId == associationId);
            if (fromUtc.HasValue)
                query = query.Where(x => x.ScheduledAtUtc >= fromUtc.Value);
            return await query.OrderBy(x => x.ScheduledAtUtc)
                .ThenBy(x => x.Id).ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersProxyGrant> AddProxyGrantAsync(
            Plan4OwnersProxyGrant grant,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (grant == null)
                throw new ArgumentNullException(nameof(grant));
            grant.HolderKey = RequireText(
                grant.HolderKey, "مفتاح حامل التوكيل", 128);
            grant.HolderName = RequireText(
                grant.HolderName, "اسم حامل التوكيل", 200);
            grant.DocumentReference = Clean(grant.DocumentReference,
                "مرجع مستند التوكيل", 256);
            RequireDate(grant.IssuedOn, "تاريخ إصدار التوكيل");
            RequireDate(grant.ValidFrom, "بداية صلاحية التوكيل");
            if (grant.ValidTo.HasValue &&
                grant.ValidTo.Value < grant.ValidFrom)
                throw Fail("نهاية صلاحية التوكيل لا تسبق بدايتها.");
            var grantor = await RequireUnitAsync(grant.GrantorUnitId,
                cancellationToken);
            if (grant.HolderUnitId.HasValue)
            {
                var holder = await RequireUnitAsync(
                    grant.HolderUnitId.Value, cancellationToken);
                if (holder.AssociationId != grantor.AssociationId)
                    throw Fail("وحدة حامل التوكيل من اتحاد آخر.");
            }
            if (grant.MeetingId.HasValue)
            {
                var meeting = await RequireMeetingAsync(
                    grant.MeetingId.Value, cancellationToken);
                if (meeting.AssociationId != grantor.AssociationId)
                    throw Fail("اجتماع التوكيل المقيّد من اتحاد آخر.");
            }
            StampNew(grant);
            _context.Set<Plan4OwnersProxyGrant>().Add(grant);
            return grant;
        }

        /// <summary>
        /// تسجيل حضور وحدة في اجتماع؛ وحدة واحدة سطر واحد،
        /// والتوكيل إلزامي لطريقة التوكيل وحدها ومن نفس
        /// الوحدة الموكِّلة (ومقيّده باجتماعه إن قُيّد).
        /// </summary>
        public async Task<Plan4OwnersMeetingAttendance>
            RecordAttendanceAsync(Plan4OwnersMeetingAttendance attendance,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (attendance == null)
                throw new ArgumentNullException(nameof(attendance));
            if (!Enum.IsDefined(attendance.Mode))
                throw Fail("طريقة تمثيل الوحدة غير معروفة.");
            var meeting = await RequireMeetingAsync(
                attendance.MeetingId, cancellationToken);
            var unit = await RequireUnitAsync(attendance.UnitId,
                cancellationToken);
            if (unit.AssociationId != meeting.AssociationId)
                throw Fail("وحدة الحضور ليست من اتحاد الاجتماع.");
            if (attendance.Mode == Plan4OwnersAttendanceMode.ByProxy)
            {
                if (!attendance.ProxyId.HasValue)
                    throw Fail("الحضور بتوكيل يحتاج توكيلًا مسجلًا.");
                var proxy = await _context.Set<Plan4OwnersProxyGrant>()
                    .FirstOrDefaultAsync(
                        x => x.Id == attendance.ProxyId.Value,
                        cancellationToken)
                    ?? throw Fail("توكيل الحضور غير موجود.");
                if (proxy.GrantorUnitId != attendance.UnitId)
                    throw Fail("التوكيل ليس من الوحدة الحاضرة به.");
                if (proxy.MeetingId.HasValue &&
                    proxy.MeetingId.Value != attendance.MeetingId)
                    throw Fail("التوكيل مقيّد باجتماع آخر.");
                if (proxy.RevokedOn.HasValue)
                    throw Fail("التوكيل ملغى فلا حضور به.");
            }
            else if (attendance.ProxyId.HasValue)
                throw Fail("الحضور بغير توكيل لا يحمل توكيلًا.");
            if (await ExistsAsync<Plan4OwnersMeetingAttendance>(x =>
                    x.MeetingId == attendance.MeetingId &&
                    x.UnitId == attendance.UnitId, attendance,
                    cancellationToken))
                throw Fail("الوحدة مسجلة الحضور أصلًا في هذا الاجتماع.");
            _context.Set<Plan4OwnersMeetingAttendance>().Add(attendance);
            return attendance;
        }

        public async Task<Plan4OwnersResolution> AddResolutionAsync(
            Plan4OwnersResolution resolution,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (resolution == null)
                throw new ArgumentNullException(nameof(resolution));
            resolution.Title = RequireText(
                resolution.Title, "عنوان القرار", 300);
            resolution.ResolutionText = RequireText(
                resolution.ResolutionText, "نص القرار", int.MaxValue);
            resolution.Notes = Clean(
                resolution.Notes, "ملاحظات القرار", int.MaxValue);
            RequireFraction(resolution.RequiredFraction,
                "نسبة إقرار القرار");
            if (!Enum.IsDefined(resolution.Denominator) ||
                !Enum.IsDefined(resolution.Comparison) ||
                !Enum.IsDefined(resolution.Status))
                throw Fail("قاعدة إقرار القرار أو حالته غير معروفة.");
            await RequireMeetingAsync(resolution.MeetingId,
                cancellationToken);
            StampNew(resolution);
            _context.Set<Plan4OwnersResolution>().Add(resolution);
            return resolution;
        }

        /// <summary>تسجيل صوت وحدة على قرار؛ وحدة واحدة صوت واحد.</summary>
        public async Task<Plan4OwnersResolutionBallot> RecordBallotAsync(
            Plan4OwnersResolutionBallot ballot,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (ballot == null)
                throw new ArgumentNullException(nameof(ballot));
            if (!Enum.IsDefined(ballot.Choice))
                throw Fail("اختيار الصوت غير معروف.");
            var resolution = await _context.Set<Plan4OwnersResolution>()
                .FirstOrDefaultAsync(x => x.Id == ballot.ResolutionId,
                    cancellationToken)
                ?? throw Fail("قرار التصويت غير موجود.");
            var meeting = await RequireMeetingAsync(
                resolution.MeetingId, cancellationToken);
            var unit = await RequireUnitAsync(ballot.UnitId,
                cancellationToken);
            if (unit.AssociationId != meeting.AssociationId)
                throw Fail("وحدة الصوت ليست من اتحاد الاجتماع.");
            if (ballot.ProxyId.HasValue)
            {
                var proxy = await _context.Set<Plan4OwnersProxyGrant>()
                    .FirstOrDefaultAsync(
                        x => x.Id == ballot.ProxyId.Value,
                        cancellationToken)
                    ?? throw Fail("توكيل الصوت غير موجود.");
                if (proxy.GrantorUnitId != ballot.UnitId)
                    throw Fail("توكيل الصوت ليس من الوحدة المصوِّتة.");
                if (proxy.RevokedOn.HasValue)
                    throw Fail("توكيل الصوت ملغى.");
            }
            if (await ExistsAsync<Plan4OwnersResolutionBallot>(x =>
                    x.ResolutionId == ballot.ResolutionId &&
                    x.UnitId == ballot.UnitId, ballot,
                    cancellationToken))
                throw Fail("الوحدة صوّتت أصلًا على هذا القرار.");
            _context.Set<Plan4OwnersResolutionBallot>().Add(ballot);
            return ballot;
        }

        public async Task<IReadOnlyList<Plan4OwnersResolution>>
            ListResolutionsAsync(long meetingId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Meeting(
                _context, meetingId);
            return await _context.Set<Plan4OwnersResolution>()
                .Where(x => x.MeetingId == meetingId)
                .OrderBy(x => x.Id).ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersResolutionBallot>>
            ListBallotsAsync(long resolutionId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Resolution(
                _context, resolutionId);
            return await _context.Set<Plan4OwnersResolutionBallot>()
                .Where(x => x.ResolutionId == resolutionId)
                .OrderBy(x => x.UnitId).ToListAsync(cancellationToken);
        }

        // ===================== الصيانة وأوامر الشغل =====================

        public async Task<Plan4OwnersMaintenancePlan>
            AddMaintenancePlanAsync(Plan4OwnersMaintenancePlan plan,
                IReadOnlyCollection<Plan4OwnersMaintenanceChecklistItem>?
                    checklistItems = null,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            plan.AssetName = RequireText(plan.AssetName, "اسم الأصل", 200);
            plan.TaskTitle = RequireText(
                plan.TaskTitle, "عنوان مهمة الصيانة", 300);
            plan.ResponsibleName = Clean(
                plan.ResponsibleName, "مسؤول الصيانة", 200);
            if (!Enum.IsDefined(plan.FrequencyUnit) ||
                !Enum.IsDefined(plan.Policy))
                throw Fail("دورية خطة الصيانة أو سياستها غير معروفة.");
            if (plan.IntervalCount < 1 || plan.GraceDays < 0 ||
                plan.LeadAlertDays < 0)
                throw Fail("فاصل الصيانة لا يقل عن 1 والسماح والتنبيه " +
                           "لا يكونان سالبين.");
            RequireDate(plan.AnchorDate, "تاريخ إرساء خطة الصيانة");
            if (plan.EstimatedCost.HasValue)
                RequireMoney(plan.EstimatedCost.Value,
                    "التكلفة التقديرية للصيانة", allowZero: true);
            await RequireAssociationAsync(plan.AssociationId,
                cancellationToken);
            var orders = new HashSet<int>();
            if (checklistItems != null)
                foreach (var item in checklistItems)
                {
                    item.ItemText = RequireText(
                        item.ItemText, "بند قائمة فحص الصيانة", 500);
                    if (item.SortOrder < 1 || !orders.Add(item.SortOrder))
                        throw Fail("ترتيب بنود قائمة الفحص يبدأ من 1 " +
                                   "بلا تكرار.");
                    item.Plan = plan;
                }
            StampNew(plan);
            _context.Set<Plan4OwnersMaintenancePlan>().Add(plan);
            if (checklistItems != null)
                foreach (var item in checklistItems)
                    _context.Set<Plan4OwnersMaintenanceChecklistItem>()
                        .Add(item);
            return plan;
        }

        public async Task<IReadOnlyList<Plan4OwnersMaintenancePlan>>
            ListMaintenancePlansAsync(long associationId,
                bool activeOnly = false,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var query = _context.Set<Plan4OwnersMaintenancePlan>()
                .Where(x => x.AssociationId == associationId);
            if (activeOnly)
                query = query.Where(x => x.IsActive);
            return await query.OrderBy(x => x.AssetName)
                .ThenBy(x => x.Id).ToListAsync(cancellationToken);
        }

        /// <summary>
        /// تسجيل تنفيذ صيانة ببنوده المنجزة، وتحديث آخر تنفيذ
        /// على الخطة إن كان هذا أحدث منه (لا يتراجع التاريخ
        /// بتنفيذ قديم يُسجل متأخرًا).
        /// </summary>
        public async Task<Plan4OwnersMaintenanceCompletion>
            RecordMaintenanceCompletionAsync(
                Plan4OwnersMaintenanceCompletion completion,
                IReadOnlyCollection<Plan4OwnersMaintenanceCompletionItem>?
                    items = null,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (completion == null)
                throw new ArgumentNullException(nameof(completion));
            RequireDate(completion.CompletedOn, "تاريخ تنفيذ الصيانة");
            if (completion.ActualCost.HasValue)
                RequireMoney(completion.ActualCost.Value,
                    "التكلفة الفعلية للصيانة", allowZero: true);
            completion.PerformedBy = Clean(
                completion.PerformedBy, "منفذ الصيانة", 200);
            completion.Notes = Clean(
                completion.Notes, "ملاحظات تنفيذ الصيانة", int.MaxValue);
            var plan = await _context.Set<Plan4OwnersMaintenancePlan>()
                .FirstOrDefaultAsync(x => x.Id == completion.PlanId,
                    cancellationToken)
                ?? throw Fail("خطة الصيانة غير موجودة.");
            var seen = new HashSet<long>();
            if (items != null)
                foreach (var item in items)
                {
                    if (!seen.Add(item.ChecklistItemId))
                        throw Fail("بند قائمة فحص مكرر في التنفيذ الواحد.");
                    var checklist = await _context
                        .Set<Plan4OwnersMaintenanceChecklistItem>()
                        .FirstOrDefaultAsync(
                            x => x.Id == item.ChecklistItemId,
                            cancellationToken)
                        ?? throw Fail("بند قائمة فحص التنفيذ غير موجود.");
                    if (checklist.PlanId != completion.PlanId)
                        throw Fail("بند قائمة الفحص من خطة صيانة أخرى.");
                    item.Completion = completion;
                }
            if (plan.LastCompletedOn == null ||
                completion.CompletedOn > plan.LastCompletedOn.Value)
            {
                plan.LastCompletedOn = completion.CompletedOn;
                Touch(plan);
            }
            StampNew(completion);
            _context.Set<Plan4OwnersMaintenanceCompletion>()
                .Add(completion);
            if (items != null)
                foreach (var item in items)
                    _context.Set<Plan4OwnersMaintenanceCompletionItem>()
                        .Add(item);
            return completion;
        }

        public async Task<IReadOnlyList<Plan4OwnersMaintenanceCompletion>>
            ListMaintenanceCompletionsAsync(long planId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4MaintenancePlan(
                _context, planId);
            return await _context.Set<Plan4OwnersMaintenanceCompletion>()
                .Where(x => x.PlanId == planId)
                .OrderByDescending(x => x.CompletedOn)
                .ThenByDescending(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersWorkOrder> AddWorkOrderAsync(
            Plan4OwnersWorkOrder workOrder,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (workOrder == null)
                throw new ArgumentNullException(nameof(workOrder));
            workOrder.Title = RequireText(
                workOrder.Title, "عنوان أمر الشغل", 300);
            workOrder.Description = Clean(workOrder.Description,
                "وصف أمر الشغل", int.MaxValue);
            workOrder.AssignedTo = Clean(
                workOrder.AssignedTo, "المسند إليه أمر الشغل", 200);
            workOrder.CompletedBy = Clean(
                workOrder.CompletedBy, "منفذ أمر الشغل", 200);
            workOrder.CompletionNote = Clean(workOrder.CompletionNote,
                "ملاحظة إتمام أمر الشغل", int.MaxValue);
            workOrder.VerifiedBy = Clean(
                workOrder.VerifiedBy, "محقق أمر الشغل", 200);
            if (!Enum.IsDefined(workOrder.Source) ||
                !Enum.IsDefined(workOrder.Priority) ||
                !Enum.IsDefined(workOrder.Status))
                throw Fail("منشأ أمر الشغل أو أولويته أو حالته " +
                           "غير معروفة.");
            if (workOrder.EstimatedCost.HasValue)
                RequireMoney(workOrder.EstimatedCost.Value,
                    "التكلفة التقديرية لأمر الشغل", allowZero: true);
            if (workOrder.ActualCost.HasValue)
                RequireMoney(workOrder.ActualCost.Value,
                    "التكلفة الفعلية لأمر الشغل", allowZero: true);
            await RequireAssociationAsync(workOrder.AssociationId,
                cancellationToken);
            var now = _utcNow();
            if (workOrder.CreatedAtUtc == default)
                workOrder.CreatedAtUtc = now;
            if (workOrder.UpdatedAtUtc == default)
                workOrder.UpdatedAtUtc = now;
            if (workOrder.RowVersion == 0)
                workOrder.RowVersion = 1;
            _context.Set<Plan4OwnersWorkOrder>().Add(workOrder);
            return workOrder;
        }

        public async Task<IReadOnlyList<Plan4OwnersWorkOrder>>
            ListWorkOrdersAsync(long associationId,
                bool openOnly = false,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var query = _context.Set<Plan4OwnersWorkOrder>()
                .Where(x => x.AssociationId == associationId);
            if (openOnly)
                query = query.Where(x =>
                    x.Status != Plan4OwnersWorkOrderStatus.Completed &&
                    x.Status != Plan4OwnersWorkOrderStatus.Verified &&
                    x.Status != Plan4OwnersWorkOrderStatus.Closed &&
                    x.Status != Plan4OwnersWorkOrderStatus.Cancelled);
            return await query
                .OrderBy(x => x.DueAtUtc == null)
                .ThenBy(x => x.DueAtUtc).ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// تغيير حالة أمر شغل وختمه؛ صحة الانتقال نفسه وسياسة
        /// التحقق منطق حوكمة (OwnersWorkOrderLogic) لا حفظ.
        /// </summary>
        public async Task<Plan4OwnersWorkOrder> SetWorkOrderStatusAsync(
            long workOrderId, Plan4OwnersWorkOrderStatus status,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            if (!Enum.IsDefined(status))
                throw Fail("حالة أمر الشغل غير معروفة.");
            var workOrder = await _context.Set<Plan4OwnersWorkOrder>()
                .FirstOrDefaultAsync(x => x.Id == workOrderId,
                    cancellationToken)
                ?? throw Fail("أمر الشغل غير موجود.");
            workOrder.Status = status;
            workOrder.RowVersion++;
            workOrder.UpdatedAtUtc = _utcNow();
            return workOrder;
        }

        // ===================== مساعدات داخلية =====================

        private static OwnersRepositoryException Fail(string message) =>
            new(message);

        private void StampNew(Plan4OwnersEntity entity)
        {
            var now = _utcNow();
            if (entity.CreatedAtUtc == default)
                entity.CreatedAtUtc = now;
            if (entity.UpdatedAtUtc == default)
                entity.UpdatedAtUtc = now;
            if (entity.RowVersion == 0)
                entity.RowVersion = 1;
        }

        private void StampNew(Plan4OwnersAppendOnlyEntity entity)
        {
            if (entity.CreatedAtUtc == default)
                entity.CreatedAtUtc = _utcNow();
        }

        private void Touch(Plan4OwnersEntity entity)
        {
            entity.RowVersion++;
            entity.UpdatedAtUtc = _utcNow();
        }

        /// <summary>
        /// وجود صف مطابق محفوظًا أو مُجهّزًا محليًا (غير الكيان
        /// نفسه) — فالتكرار يُرفض قبل الحفظ لا عند قيود القاعدة.
        /// </summary>
        private async Task<bool> ExistsAsync<T>(
            System.Linq.Expressions.Expression<Func<T, bool>> predicate,
            T self, CancellationToken cancellationToken)
            where T : class
        {
            var compiled = predicate.Compile();
            if (_context.Set<T>().Local.Any(
                    x => !ReferenceEquals(x, self) && compiled(x)))
                return true;
            return await _context.Set<T>()
                .AnyAsync(predicate, cancellationToken);
        }

        private async Task<Plan4OwnersAssociation>
            RequireAssociationAsync(long associationId,
                CancellationToken cancellationToken) =>
            await GetAssociationAsync(associationId, cancellationToken)
            ?? _context.Set<Plan4OwnersAssociation>().Local
                .FirstOrDefault(x => x.Id == associationId && x.Id != 0)
            ?? throw Fail($"الاتحاد {associationId} غير موجود.");

        private async Task<Plan4OwnersUnit> RequireUnitAsync(
            long unitId, CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersUnit>()
                .FirstOrDefaultAsync(x => x.Id == unitId,
                    cancellationToken)
            ?? throw Fail($"الوحدة {unitId} غير موجودة.");

        private async Task<Plan4OwnersClaim> RequireClaimRowAsync(
            long claimRowId, CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersClaim>()
                .FirstOrDefaultAsync(x => x.Id == claimRowId,
                    cancellationToken)
            ?? throw Fail($"المطالبة {claimRowId} غير موجودة.");

        private async Task<Plan4OwnersReceipt> RequireReceiptAsync(
            long receiptId, CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersReceipt>()
                .FirstOrDefaultAsync(x => x.Id == receiptId,
                    cancellationToken)
            ?? throw Fail($"الإيصال {receiptId} غير موجود.");

        private async Task<Plan4OwnersMeeting> RequireMeetingAsync(
            long meetingId, CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersMeeting>()
                .FirstOrDefaultAsync(x => x.Id == meetingId,
                    cancellationToken)
            ?? throw Fail($"الاجتماع {meetingId} غير موجود.");

        private static void ValidateAllocationShape(
            Plan4OwnersReceiptAllocation allocation)
        {
            if (allocation == null)
                throw Fail("تخصيص إيصال فارغ.");
            if (!Enum.IsDefined(allocation.Source))
                throw Fail("مصدر تخصيص الإيصال غير معروف.");
            RequireMoney(allocation.Amount, "مبلغ تخصيص الإيصال");
            RequireDate(allocation.AllocationDate, "تاريخ تخصيص الإيصال");
        }

        private static void RequireFundKind(Plan4OwnersFundKind kind)
        {
            if (!Enum.IsDefined(kind))
                throw Fail($"صندوق اتحاد ملاك غير معروف: {(int)kind}.");
        }

        private static string RequireText(
            string? value, string label, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw Fail($"{label} مطلوب.");
            var text = value.Trim();
            if (text.Length > maxLength)
                throw Fail($"{label} أطول من {maxLength} خانة.");
            return text;
        }

        private static string? Clean(
            string? value, string label, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var text = value.Trim();
            if (text.Length > maxLength)
                throw Fail($"{label} أطول من {maxLength} خانة.");
            return text;
        }

        private static void RequireMoney(decimal value, string label,
            bool allowZero = false, bool allowNegative = false)
        {
            if (value != Math.Round(value, 2,
                    MidpointRounding.AwayFromZero))
                throw Fail($"{label} يجب أن يكون بقرشين عشريين " +
                           "تمامًا — لا تقريب صامت لمبلغ مالي.");
            if (!allowNegative && value < 0m)
                throw Fail($"{label} لا يكون سالبًا.");
            if (!allowZero && !allowNegative && value == 0m)
                throw Fail($"{label} يجب أن يكون أكبر من صفر.");
        }

        private static void RequireFraction(decimal value, string label)
        {
            if (value <= 0m || value > 1m ||
                value != Math.Round(value, 6))
                throw Fail($"{label} كسر أكبر من صفر ولا يتجاوز 1 " +
                           "بست خانات عشرية على الأكثر.");
        }

        private static void RequireDate(DateOnly value, string label)
        {
            if (value == default)
                throw Fail($"{label} مطلوب — لا تاريخ افتراضي صامت.");
        }
    }
}
