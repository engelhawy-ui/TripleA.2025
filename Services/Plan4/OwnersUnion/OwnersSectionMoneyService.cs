using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهمة 57 (إيصال مرقم وتوزيع ودفع مقدم وعكس
    /// فعلي محفوظ): خدمة قسم الاتحاد فوق كيانات Plan4
    /// ومستودعها القائم، بلا ازدواج مال مع جداول الاتحاد
    /// القائمة:
    /// - مطالبات الاتحاد القائمة تُرآى مطالبات Plan4
    ///   (ClaimId = L{سطر المطالبة}) مبلغها = متبقي السطر
    ///   في الجداول القائمة، فموقفها بعد تخصيصات إيصالات
    ///   Plan4 هو المتبقي الحقيقي، وأي سداد لاحق من شاشة
    ///   الاتحاد القائمة ينعكس عند المزامنة التالية.
    /// - الإيصال الجديد مال جديد يُحفظ في Plan4 وحده
    ///   (مرقم سنويًا، موزع أقدم مطالبة أولًا، والباقي دفع
    ///   مقدم لوحدته وصندوقه) ولا يُكتب سدادًا في الجداول
    ///   القائمة، فلا يُحسب مرتين. شاشة الاتحاد القائمة
    ///   لا ترى إيصالات Plan4 بعد — حدّ معلن حتى توحيد
    ///   الشاشتين، وأرقام القسم تجمع الطرفين بلا ازدواج.
    /// - العكس برقم عكس مستقل يعيد فتح المطالبات، وتطبيق
    ///   الدفع المقدم صريح بضغطة لا صامت.
    /// - شهر مقفل (مهمة 58) يرفض إيصالًا مؤرخًا فيه.
    /// كل كتابة في DbContext واحد بحفظ واحد لكل إجراء.
    /// </summary>
    public sealed record OwnersIssuedReceiptResult(
        Plan4OwnersReceipt Receipt,
        IReadOnlyList<(string ClaimTitle, decimal Amount)>
            Allocations,
        decimal AdvanceAmount);

    public sealed record OwnersMirrorSyncResult(
        int MirroredClaims,
        IReadOnlyList<string> Warnings);

    public sealed class OwnersSectionMoneyService
    {
        private readonly DbContext _context;
        private readonly OwnersRepository _repository;

        public OwnersSectionMoneyService(DbContext context)
        {
            _context = context
                ?? throw new ArgumentNullException(nameof(context));
            _repository = new OwnersRepository(context);
        }

        // ===================== مرآة المطالبات =====================

        /// <summary>
        /// مزامنة مرآة مطالبات Plan4 من مطالبات الاتحاد
        /// القائمة: سطر جديد بمتبقٍ موجب يُنشأ، وقائم يُحدَّث
        /// مبلغه لمتبقيه القائم وعنوانه واستحقاقه، وملغاة
        /// قائمًا تُلغى مرآتها بسببها، ومسدد كليًا قائمًا
        /// بلا تخصيص Plan4 تُلغى مرآته بسبب «سُدد قائمًا».
        /// تحذير صريح إن تجاوز تخصيص Plan4 متبقيًا قائمًا
        /// نقص بسداد من الشاشة القائمة (تحصيل مزدوج محتمل
        /// يحتاج قرارًا، لا يُخفى ولا يُصحح صامتًا).
        /// </summary>
        public async Task<OwnersMirrorSyncResult>
            SyncMirrorClaimsAsync(
                long plan4AssociationId,
                IReadOnlyList<OwnersCharge> existingCharges,
                IReadOnlyDictionary<int, long>
                    plan4UnitIdByExistingUnitId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            if (existingCharges == null
                || plan4UnitIdByExistingUnitId == null)
                throw Fail("مطالبات الاتحاد وخريطة وحداته مطلوبة.");

            var mirrors = await _context.Set<Plan4OwnersClaim>()
                .Where(c => c.AssociationId == plan4AssociationId)
                .ToListAsync(cancellationToken);
            var mirrorByClaimId = mirrors
                .ToDictionary(c => c.ClaimId, StringComparer.Ordinal);
            var allocatedByClaimRowId = await ActiveAllocationsAsync(
                mirrors.Select(m => m.Id).ToList(),
                cancellationToken);
            var warnings = new List<string>();
            int mirrored = 0;

            foreach (var charge in existingCharges
                         .OrderBy(c => c.DueDate).ThenBy(c => c.Id))
            {
                foreach (var line in charge.Lines
                             .OrderBy(l => l.Id))
                {
                    if (!plan4UnitIdByExistingUnitId.TryGetValue(
                            line.UnitId, out long plan4UnitId))
                        continue;
                    string claimId = $"L{line.Id}";
                    decimal legacyRemaining = line.Amount
                        - line.Payments.Sum(p => p.EffectiveAmount);
                    bool chargeCancelled = charge.Status
                        == OwnersUnionConstants.ChargeCancelled;
                    mirrorByClaimId.TryGetValue(claimId,
                        out var mirror);
                    decimal allocated = mirror == null
                        ? 0m
                        : allocatedByClaimRowId.GetValueOrDefault(
                            mirror.Id);

                    if (mirror == null)
                    {
                        if (chargeCancelled
                            || legacyRemaining <= 0m)
                            continue;
                        mirror = await _repository.AddClaimAsync(
                            new Plan4OwnersClaim
                            {
                                AssociationId = plan4AssociationId,
                                ClaimId = claimId,
                                UnitId = plan4UnitId,
                                FundKind =
                                    Plan4OwnersFundKind.Operating,
                                Title = Truncate(
                                    charge.Title
                                    + (charge.PeriodLabel == null
                                        ? string.Empty
                                        : $" — {charge.PeriodLabel}"),
                                    300),
                                Amount = legacyRemaining,
                                DueDate = DateOnly.FromDateTime(
                                    charge.DueDate),
                                IssuedDate = DateOnly.FromDateTime(
                                    charge.IssuedAtUtc)
                            }, cancellationToken);
                        mirrorByClaimId[claimId] = mirror;
                        mirrored++;
                        continue;
                    }

                    bool changed = false;
                    // عكس سداد قائم (PAY) بعد إغلاق المرآة
                    // «سُددت كليًا قائمًا» يعيد فتحها بمتبقيها
                    // الجديد؛ إلغاء آخر (مطالبة ملغاة/يدوي)
                    // لا يُفتح صامتًا.
                    if (!chargeCancelled && mirror.IsCancelled
                        && legacyRemaining > 0m
                        && (mirror.CancelReason ?? string.Empty)
                            .StartsWith("سُددت كليًا في جداول",
                                StringComparison.Ordinal))
                    {
                        mirror.IsCancelled = false;
                        mirror.CancelReason = null;
                        mirror.Amount = Math.Max(
                            legacyRemaining, allocated);
                        changed = true;
                    }
                    else if (chargeCancelled && !mirror.IsCancelled)
                    {
                        if (allocated > 0m)
                        {
                            warnings.Add(
                                $"المطالبة «{charge.Title}» أُلغيت " +
                                "في جداول الاتحاد القائمة وعليها " +
                                "تخصيص إيصال Plan4 قائم — اعكس " +
                                "الإيصال أو راجع الإلغاء قبل أي " +
                                "تحصيل جديد عليها.");
                        }
                        else
                        {
                            mirror.IsCancelled = true;
                            mirror.CancelReason = Truncate(
                                charge.CancelReason
                                ?? "أُلغيت في جداول الاتحاد القائمة.",
                                500);
                            changed = true;
                        }
                    }
                    else if (!mirror.IsCancelled)
                    {
                        if (legacyRemaining <= 0m
                            && allocated == 0m)
                        {
                            mirror.IsCancelled = true;
                            mirror.CancelReason =
                                "سُددت كليًا في جداول الاتحاد " +
                                "القائمة، فأُغلقت مرآتها في Plan4.";
                            changed = true;
                        }
                        else
                        {
                            // المبلغ = المتبقي القائم، فالموقف
                            // بعده = المتبقي الحقيقي بعد Plan4.
                            decimal amount = Math.Max(
                                legacyRemaining, allocated);
                            if (allocated > legacyRemaining)
                                warnings.Add(
                                    $"مطالبة «{charge.Title}»: " +
                                    "تخصيص إيصالات Plan4 " +
                                    $"({allocated:0.00}) تجاوز " +
                                    "متبقيها في الجداول القائمة " +
                                    $"({legacyRemaining:0.00}) — " +
                                    "سداد من الشاشة القائمة بعد " +
                                    "إيصال Plan4؛ راجع قبل تحصيل " +
                                    "جديد حتى لا يزدوج التحصيل.");
                            if (mirror.Amount != amount)
                            {
                                mirror.Amount = amount;
                                changed = true;
                            }
                            var due = DateOnly.FromDateTime(
                                charge.DueDate);
                            if (mirror.DueDate != due)
                            {
                                mirror.DueDate = due;
                                changed = true;
                            }
                        }
                    }
                    if (changed)
                    {
                        mirror.RowVersion++;
                        mirror.UpdatedAtUtc = DateTime.UtcNow;
                        mirrored++;
                    }
                }
            }
            await _context.SaveChangesAsync(cancellationToken);
            return new OwnersMirrorSyncResult(mirrored, warnings);
        }

        // ===================== إيصالات =====================

        /// <summary>
        /// إصدار إيصال مرقم محفوظ: توزيع أقدم مطالبة مفتوحة
        /// أولًا على مرآة مطالبات الوحدة، والباقي دفع مقدم
        /// في الصندوق المختار. مطالبات المرآة كلها تشغيل
        /// (القائم بلا تصنيف صناديق)، فدفع مقدم احتياطي/
        /// وديعة يبقى محفوظًا لصندوقه ولا يُطبق إلا على
        /// مطالبات مصنفة لذلك الصندوق لاحقًا.
        /// </summary>
        public async Task<OwnersIssuedReceiptResult>
            IssueReceiptAsync(
                long plan4AssociationId, long plan4UnitId,
                decimal amount, DateOnly receiptDate,
                OwnersFundKind advanceFund, string? method,
                string? reference,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            if (amount <= 0m || Math.Round(amount, 2) != amount)
                throw Fail(
                    "مبلغ الإيصال يجب أن يكون موجبًا بقرشين " +
                    "على الأكثر.");
            await RequirePeriodOpenAsync(
                plan4AssociationId, receiptDate, cancellationToken);

            var association = await _repository
                .GetAssociationAsync(plan4AssociationId,
                    cancellationToken)
                ?? throw Fail("اتحاد Plan4 غير موجود.");
            var claims = await OpenClaimsAsync(
                plan4UnitId, cancellationToken);
            decimal left = amount;
            var allocations =
                new List<Plan4OwnersReceiptAllocation>();
            var summary =
                new List<(string ClaimTitle, decimal Amount)>();
            foreach (var (claim, remaining) in claims)
            {
                if (left <= 0m) break;
                decimal part = Math.Min(left, remaining);
                allocations.Add(new Plan4OwnersReceiptAllocation
                {
                    ClaimId = claim.Id,
                    Amount = part,
                    Source =
                        Plan4OwnersAllocationSource.ReceiptCash,
                    AllocationDate = receiptDate
                });
                summary.Add((claim.Title, part));
                left -= part;
            }

            int sequence = await NextReceiptSequenceAsync(
                association, receiptDate.Year, cancellationToken);
            string number =
                $"{association.ReceiptPrefix}-{receiptDate.Year}" +
                $"-{sequence:D6}";
            var receipt = new Plan4OwnersReceipt
            {
                AssociationId = plan4AssociationId,
                Number = number,
                Sequence = sequence,
                ReceiptYear = receiptDate.Year,
                UnitId = plan4UnitId,
                Amount = amount,
                ReceiptDate = receiptDate,
                Method = method,
                Reference = reference,
                AdvanceFundKind = (Plan4OwnersFundKind)advanceFund,
                AdvanceOriginalAmount = left,
                Status = Plan4OwnersReceiptStatus.Posted
            };
            await _repository.AddReceiptAsync(
                receipt, allocations, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return new OwnersIssuedReceiptResult(
                receipt, summary, left);
        }

        /// <summary>عكس إيصال محفوظ برقم عكس مستقل وسبب إلزامي.</summary>
        public async Task<Plan4OwnersReceipt> ReverseReceiptAsync(
            long receiptId, DateOnly reversalDate, string reason,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            // خطة 4 مهمة 39: إيصال قسم الاتحاد سجل مديول
            // خطة 4؛ عكسه يمر بسياسة صلاحية السجل في
            // الخدمة فوق صلاحية القسم القائمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-receipt",
                receiptId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var receipt = await _context.Set<Plan4OwnersReceipt>()
                .FirstOrDefaultAsync(r => r.Id == receiptId,
                    cancellationToken)
                ?? throw Fail("الإيصال المحدد غير موجود.");
            await RequirePeriodOpenAsync(
                receipt.AssociationId, reversalDate,
                cancellationToken);
            var association = await _repository
                .GetAssociationAsync(receipt.AssociationId,
                    cancellationToken)
                ?? throw Fail("اتحاد الإيصال غير موجود.");
            int sequence = await NextReversalSequenceAsync(
                association, reversalDate.Year, cancellationToken);
            string reversalNumber =
                $"{association.ReceiptPrefix}-REV-" +
                $"{reversalDate.Year}-{sequence:D6}";
            var reversed = await _repository.ReverseReceiptAsync(
                receiptId, reversalNumber, reversalDate, reason,
                cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return reversed;
        }

        /// <summary>
        /// تطبيق دفع مقدم إيصال على أقدم مطالبة مفتوحة
        /// لوحدته وصندوقه، بالمبلغ الممكن كله. بلا مطالبة
        /// مناسبة يبقى الدفع المقدم محفوظًا ويُقال ذلك.
        /// </summary>
        public async Task<(decimal Applied, string ClaimTitle)>
            ApplyAdvanceAsync(
                long receiptId, DateOnly allocationDate,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            var receipt = await _context.Set<Plan4OwnersReceipt>()
                .FirstOrDefaultAsync(r => r.Id == receiptId,
                    cancellationToken)
                ?? throw Fail("الإيصال المحدد غير موجود.");
            if (receipt.AdvanceRemaining <= 0m)
                throw Fail(
                    $"لا دفع مقدم متبقٍ على الإيصال {receipt.Number}.");
            await RequirePeriodOpenAsync(
                receipt.AssociationId, allocationDate,
                cancellationToken);
            var claims = await OpenClaimsAsync(
                receipt.UnitId, cancellationToken,
                (OwnersFundKind)receipt.AdvanceFundKind);
            if (claims.Count == 0)
                throw Fail(
                    "لا مطالبة مفتوحة لوحدة الإيصال في صندوق " +
                    "دفعه المقدم — يبقى الدفع المقدم محفوظًا " +
                    "لوحدته وصندوقه حتى تصدر مطالبة مناسبة.");
            var (claim, remaining) = claims[0];
            decimal applied = Math.Min(
                receipt.AdvanceRemaining, remaining);
            await _repository.ApplyAdvanceAsync(
                receiptId, claim.Id, applied, allocationDate,
                cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return (applied, claim.Title);
        }

        /// <summary>رد دفع مقدم متبقٍ لصاحبه بسبب مكتوب.</summary>
        public async Task<Plan4OwnersAdvanceRefund>
            RefundAdvanceAsync(
                long receiptId, decimal amount,
                DateOnly refundDate, string reason,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            var receipt = await _context.Set<Plan4OwnersReceipt>()
                .FirstOrDefaultAsync(r => r.Id == receiptId,
                    cancellationToken)
                ?? throw Fail("الإيصال المحدد غير موجود.");
            await RequirePeriodOpenAsync(
                receipt.AssociationId, refundDate,
                cancellationToken);
            var refund = await _repository.AddAdvanceRefundAsync(
                new Plan4OwnersAdvanceRefund
                {
                    AssociationId = receipt.AssociationId,
                    UnitId = receipt.UnitId,
                    FundKind = receipt.AdvanceFundKind,
                    Amount = amount,
                    RefundDate = refundDate,
                    Reason = reason
                },
                new[]
                {
                    new Plan4OwnersAdvanceRefundSource
                    {
                        ReceiptId = receiptId,
                        Amount = amount
                    }
                }, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return refund;
        }

        /// <summary>إيصالات الاتحاد المحفوظة بتخصيصاتها وعناوين مطالباتها.</summary>
        public async Task<IReadOnlyList<OwnersReceiptSnapshot>>
            ListReceiptSnapshotsAsync(
                long plan4AssociationId,
                IReadOnlyDictionary<long, string> unitKeyByPlan4UnitId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var receipts = await _context.Set<Plan4OwnersReceipt>()
                .AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId)
                .OrderBy(r => r.ReceiptDate).ThenBy(r => r.Id)
                .ToListAsync(cancellationToken);
            if (receipts.Count == 0)
                return Array.Empty<OwnersReceiptSnapshot>();
            var receiptIds = receipts.Select(r => r.Id).ToList();
            var allocations = await _context
                .Set<Plan4OwnersReceiptAllocation>().AsNoTracking()
                .Where(a => receiptIds.Contains(a.ReceiptId))
                .ToListAsync(cancellationToken);
            var claimIds = allocations.Select(a => a.ClaimId)
                .Distinct().ToList();
            var claims = await _context.Set<Plan4OwnersClaim>()
                .AsNoTracking()
                .Where(c => claimIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, cancellationToken);

            return receipts.Select(receipt =>
            {
                var own = allocations
                    .Where(a => a.ReceiptId == receipt.Id)
                    .OrderBy(a => a.AllocationDate).ThenBy(a => a.Id)
                    .Select(a =>
                    {
                        claims.TryGetValue(a.ClaimId, out var claim);
                        return new OwnersReceiptAllocation(
                            claim?.ClaimId ?? $"#{a.ClaimId}",
                            claim?.Title ?? "مطالبة",
                            (OwnersFundKind)(claim?.FundKind
                                ?? Plan4OwnersFundKind.Operating),
                            a.Amount,
                            (OwnersAllocationSource)a.Source,
                            a.AllocationDate.ToDateTime(
                                TimeOnly.MinValue),
                            a.IsReversed);
                    }).ToList();
                return new OwnersReceiptSnapshot(
                    receipt.Number, receipt.Sequence,
                    unitKeyByPlan4UnitId.TryGetValue(
                        receipt.UnitId, out var unitKey)
                        ? unitKey
                        : $"P-{receipt.UnitId}",
                    receipt.Amount,
                    receipt.ReceiptDate.ToDateTime(TimeOnly.MinValue),
                    receipt.Method, receipt.Reference,
                    (OwnersFundKind)receipt.AdvanceFundKind,
                    receipt.AdvanceOriginalAmount,
                    receipt.AdvanceRemaining,
                    own,
                    (OwnersReceiptStatus)receipt.Status,
                    receipt.ReversalNumber,
                    receipt.ReversalDate?.ToDateTime(
                        TimeOnly.MinValue),
                    receipt.ReversalReason,
                    receipt.IdempotencyKey);
            }).ToList();
        }

        /// <summary>معرّفات إيصالات Plan4 بأرقامها لاختيار العكس/التطبيق.</summary>
        public async Task<IReadOnlyDictionary<string, long>>
            ReceiptIdByNumberAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersReceipt>().AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId)
                .ToDictionaryAsync(r => r.Number, r => r.Id,
                    cancellationToken);
        }

        /// <summary>
        /// لقطات مطالبات المرآة المفتوحة بمتبقيها الحقيقي
        /// (بعد تخصيصات Plan4) لبناء الأعمار ونسبة التحصيل
        /// المدمجة في القسم.
        /// </summary>
        public async Task<IReadOnlyList<OwnersClaimSnapshot>>
            ListMirrorClaimSnapshotsAsync(
                long plan4AssociationId,
                IReadOnlyDictionary<long, string> unitKeyByPlan4UnitId,
                IReadOnlyDictionary<long, string> unitLabelByPlan4UnitId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var claims = await _context.Set<Plan4OwnersClaim>()
                .AsNoTracking()
                .Where(c => c.AssociationId == plan4AssociationId
                    && !c.IsCancelled)
                .OrderBy(c => c.DueDate).ThenBy(c => c.Id)
                .ToListAsync(cancellationToken);
            var allocated = await ActiveAllocationsAsync(
                claims.Select(c => c.Id).ToList(),
                cancellationToken);
            return claims.Select(claim =>
            {
                decimal done = allocated.GetValueOrDefault(claim.Id);
                decimal remaining = Math.Max(0m,
                    claim.Amount - done);
                var status = remaining <= 0m
                    ? OwnersClaimStatus.Paid
                    : done > 0m
                        ? OwnersClaimStatus.PartiallyPaid
                        : OwnersClaimStatus.Open;
                return new OwnersClaimSnapshot(
                    claim.ClaimId,
                    unitKeyByPlan4UnitId.TryGetValue(
                        claim.UnitId, out var key)
                        ? key : $"P-{claim.UnitId}",
                    unitLabelByPlan4UnitId.TryGetValue(
                        claim.UnitId, out var label) ? label : null,
                    (OwnersFundKind)claim.FundKind, claim.Title,
                    claim.Amount, done, remaining,
                    claim.DueDate.ToDateTime(TimeOnly.MinValue),
                    claim.IssuedDate.ToDateTime(TimeOnly.MinValue),
                    status, null);
            }).ToList();
        }

        /// <summary>دفع مقدم محفوظ إجمالًا (غير معكوس وغير مردود).</summary>
        public async Task<decimal> AdvanceHeldAsync(
            long plan4AssociationId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            var receipts = await _context.Set<Plan4OwnersReceipt>()
                .AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId
                    && r.Status
                        != Plan4OwnersReceiptStatus.Reversed)
                .ToListAsync(cancellationToken);
            return receipts.Sum(r => r.AdvanceRemaining);
        }

        /// <summary>
        /// صافي نقد إيصالات Plan4 الداخل فعلًا (مبالغ غير
        /// معكوسة ناقص ردود الدفع المقدم): يُضاف لرصيد
        /// الاتحاد القائم عند ضبط صناديق التصنيف حتى لا
        /// يختفي مال الإيصالات ولا يزدوج.
        /// </summary>
        public async Task<decimal> NetReceiptCashAsync(
            long plan4AssociationId,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            decimal receipts = await _context
                .Set<Plan4OwnersReceipt>().AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId
                    && r.Status
                        != Plan4OwnersReceiptStatus.Reversed)
                .SumAsync(r => (decimal?)r.Amount,
                    cancellationToken) ?? 0m;
            decimal refunds = await _context
                .Set<Plan4OwnersAdvanceRefund>().AsNoTracking()
                .Where(r => r.AssociationId == plan4AssociationId)
                .SumAsync(r => (decimal?)r.Amount,
                    cancellationToken) ?? 0m;
            return receipts - refunds;
        }

        // ===================== سياسة وتقسيط =====================

        public async Task<Plan4OwnersCollectionPolicy?>
            CurrentPolicyAsync(
                long plan4AssociationId, DateOnly asOf,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersCollectionPolicy>()
                .AsNoTracking()
                .Where(p => p.AssociationId == plan4AssociationId
                    && p.EffectiveFrom <= asOf)
                .OrderByDescending(p => p.EffectiveFrom)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<Plan4OwnersCollectionPolicy>
            SavePolicyAsync(
                Plan4OwnersCollectionPolicy policy,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));
            if (policy.ApprovalLimitAmount.HasValue
                && (policy.ApprovalLimitAmount.Value <= 0m
                    || decimal.Round(
                        policy.ApprovalLimitAmount.Value, 2)
                        != policy.ApprovalLimitAmount.Value))
                throw Fail(
                    "حد اعتماد الصرف موجب بمنزلتين عشريتين " +
                    "أو فارغ لغير المضبوط.");
            OwnersCollectionPolicyLogic.Validate(
                new OwnersCollectionPolicy(
                    policy.GraceDays, policy.FirstReminderDays,
                    policy.SecondReminderDays, policy.EscalationDays,
                    policy.LegalReferralDays, policy.LateFeePercent,
                    policy.LateFeeCapAmount));
            var existing = await _context
                .Set<Plan4OwnersCollectionPolicy>()
                .FirstOrDefaultAsync(p =>
                    p.AssociationId == policy.AssociationId
                    && p.EffectiveFrom == policy.EffectiveFrom,
                    cancellationToken);
            if (existing == null)
            {
                policy.CreatedAtUtc = DateTime.UtcNow;
                policy.UpdatedAtUtc = policy.CreatedAtUtc;
                _context.Set<Plan4OwnersCollectionPolicy>()
                    .Add(policy);
                existing = policy;
            }
            else
            {
                existing.GraceDays = policy.GraceDays;
                existing.FirstReminderDays =
                    policy.FirstReminderDays;
                existing.SecondReminderDays =
                    policy.SecondReminderDays;
                existing.EscalationDays = policy.EscalationDays;
                existing.LegalReferralDays =
                    policy.LegalReferralDays;
                existing.LateFeePercent = policy.LateFeePercent;
                existing.LateFeeCapAmount =
                    policy.LateFeeCapAmount;
                existing.ApprovalLimitAmount =
                    policy.ApprovalLimitAmount;
                existing.Notes = policy.Notes;
                existing.RowVersion++;
                existing.UpdatedAtUtc = DateTime.UtcNow;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return existing;
        }

        public async Task<Plan4OwnersInstallmentPlan>
            AddInstallmentPlanAsync(
                Plan4OwnersInstallmentPlan plan,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            // الجدول نفسه هو التحقق: إجمالي وعدد وفاصل صالحة.
            OwnersInstallmentLogic.Schedule(
                plan.TotalAmount, plan.InstallmentCount,
                plan.FirstDueDate, plan.IntervalMonths);
            if (plan.GraceDays < 0)
                throw Fail("سماح التقسيط لا يكون سالبًا.");
            if (string.IsNullOrWhiteSpace(plan.Title))
                throw Fail("عنوان اتفاق التقسيط مطلوب.");
            plan.Title = Truncate(plan.Title.Trim(), 300);
            plan.Status = Plan4OwnersInstallmentPlanStatus.Active;
            plan.CreatedAtUtc = DateTime.UtcNow;
            plan.UpdatedAtUtc = plan.CreatedAtUtc;
            _context.Set<Plan4OwnersInstallmentPlan>().Add(plan);
            await _context.SaveChangesAsync(cancellationToken);
            return plan;
        }

        public async Task<IReadOnlyList<Plan4OwnersInstallmentPlan>>
            ListInstallmentPlansAsync(
                long plan4AssociationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersInstallmentPlan>()
                .AsNoTracking()
                .Where(p => p.AssociationId == plan4AssociationId)
                .OrderByDescending(p => p.CreatedAtUtc)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// مسدد وحدة من تخصيصات إيصالات Plan4 القائمة منذ
        /// تاريخ اتفاق التقسيط (إنشاء الاتفاق) — أساس
        /// تقييم الجدول، لا سدادات الشاشة القائمة قبله.
        /// </summary>
        public async Task<decimal> PaidSinceAsync(
            long plan4UnitId, DateOnly since,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Unit(_context, plan4UnitId);
            var receiptIds = await _context
                .Set<Plan4OwnersReceipt>().AsNoTracking()
                .Where(r => r.UnitId == plan4UnitId
                    && r.Status
                        != Plan4OwnersReceiptStatus.Reversed)
                .Select(r => r.Id)
                .ToListAsync(cancellationToken);
            if (receiptIds.Count == 0) return 0m;
            return await _context
                .Set<Plan4OwnersReceiptAllocation>().AsNoTracking()
                .Where(a => receiptIds.Contains(a.ReceiptId)
                    && !a.IsReversed
                    && a.AllocationDate >= since)
                .SumAsync(a => (decimal?)a.Amount,
                    cancellationToken) ?? 0m;
        }

        // ===================== حارس الإقفال =====================

        public async Task<bool> IsPeriodClosedAsync(
            long plan4AssociationId, DateOnly date,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            return await _context.Set<Plan4OwnersPeriodClose>()
                .AsNoTracking()
                .AnyAsync(p => p.AssociationId == plan4AssociationId
                    && p.Year == date.Year && p.Month == date.Month
                    && p.Status
                        == Plan4OwnersPeriodCloseStatus.Closed,
                    cancellationToken);
        }

        public async Task RequirePeriodOpenAsync(
            long plan4AssociationId, DateOnly date,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, plan4AssociationId);
            if (await IsPeriodClosedAsync(
                    plan4AssociationId, date, cancellationToken))
                throw Fail(
                    $"شهر {date.Month}/{date.Year} مقفل في قسم " +
                    "الاتحاد — لا حركة مؤرخة فيه حتى يُعاد فتحه " +
                    "بسبب موثق من تبويب المطابقة والإقفال.");
        }

        // ===================== مساعدات =====================

        private async Task<List<(Plan4OwnersClaim Claim,
            decimal Remaining)>> OpenClaimsAsync(
            long plan4UnitId,
            CancellationToken cancellationToken,
            OwnersFundKind? fundKind = null)
        {
            var claims = await _repository.ListClaimsAsync(
                plan4UnitId, fundKind, false, cancellationToken);
            var allocated = await ActiveAllocationsAsync(
                claims.Select(c => c.Id).ToList(),
                cancellationToken);
            return claims
                .Select(c => (Claim: c, Remaining: c.Amount
                    - allocated.GetValueOrDefault(c.Id)))
                .Where(x => x.Remaining > 0m)
                .OrderBy(x => x.Claim.DueDate)
                .ThenBy(x => x.Claim.Id)
                .ToList();
        }

        private async Task<Dictionary<long, decimal>>
            ActiveAllocationsAsync(
                IReadOnlyList<long> claimRowIds,
                CancellationToken cancellationToken)
        {
            if (claimRowIds.Count == 0)
                return new Dictionary<long, decimal>();
            var rows = await _context
                .Set<Plan4OwnersReceiptAllocation>().AsNoTracking()
                .Where(a => claimRowIds.Contains(a.ClaimId)
                    && !a.IsReversed)
                .GroupBy(a => a.ClaimId)
                .Select(g => new
                {
                    ClaimId = g.Key,
                    Total = g.Sum(a => a.Amount)
                })
                .ToListAsync(cancellationToken);
            return rows.ToDictionary(r => r.ClaimId, r => r.Total);
        }

        private async Task<int> NextReceiptSequenceAsync(
            Plan4OwnersAssociation association, int year,
            CancellationToken cancellationToken)
        {
            // مهمة 46: الحجز من جدول التسلسلات لا Max+1؛
            // أكبر قائم بذرة أرضية فقط حتى لا يُعاد رقم
            // مستعمل قبل وجود صف التسلسل.
            int max = await _context.Set<Plan4OwnersReceipt>()
                .Where(r => r.AssociationId == association.Id
                    && r.ReceiptYear == year)
                .Select(r => (int?)r.Sequence)
                .MaxAsync(cancellationToken) ?? 0;
            long floor = Math.Max(
                association.FirstReceiptSequence, max + 1);
            while (true)
            {
                long sequence = await NumberSequenceAllocator
                    .ReserveAsync(_context,
                        association.CompanyId,
                        $"owners-receipt:{association.Id}",
                        year, floor, cancellationToken);
                // رقم الإيصال فريد عالميًا: بادئة مكررة عند
                // اتحاد آخر قد تصادم، فيُحجز التالي.
                bool taken = await _context
                    .Set<Plan4OwnersReceipt>()
                    .AnyAsync(r => r.Number
                        == $"{association.ReceiptPrefix}-{year}" +
                           $"-{sequence:D6}",
                        cancellationToken);
                if (!taken)
                    return checked((int)sequence);
                floor = sequence + 1;
            }
        }

        private async Task<int> NextReversalSequenceAsync(
            Plan4OwnersAssociation association, int year,
            CancellationToken cancellationToken)
        {
            string prefix =
                $"{association.ReceiptPrefix}-REV-{year}-";
            var numbers = await _context.Set<Plan4OwnersReceipt>()
                .Where(r => r.AssociationId == association.Id
                    && r.ReversalNumber != null
                    && r.ReversalNumber.StartsWith(prefix))
                .Select(r => r.ReversalNumber!)
                .ToListAsync(cancellationToken);
            int max = 0;
            foreach (string number in numbers)
                if (int.TryParse(number[prefix.Length..],
                        out int parsed) && parsed > max)
                    max = parsed;
            long floor = max + 1L;
            while (true)
            {
                long sequence = await NumberSequenceAllocator
                    .ReserveAsync(_context,
                        association.CompanyId,
                        $"owners-receipt-reversal:{association.Id}",
                        year, floor, cancellationToken);
                bool taken = await _context
                    .Set<Plan4OwnersReceipt>()
                    .AnyAsync(r => r.ReversalNumber
                        == prefix + $"{sequence:D6}",
                        cancellationToken);
                if (!taken)
                    return checked((int)sequence);
                floor = sequence + 1;
            }
        }

        private static string Truncate(string text, int maxLength) =>
            text.Length <= maxLength ? text : text[..maxLength];

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }
}
