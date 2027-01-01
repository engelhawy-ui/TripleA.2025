using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهام 54/55/56: خدمة أشخاص وملكية مؤرخة
    /// ونقل موثق (54)، وصناديق بحسابات وافتتاحي بمحضر
    /// وتحويل داخلي لا إيراد (55)، وخطط رسوم بمكونات
    /// وإصدارات بسند قرار وتصحيح بإشعار مرقّم (56).
    /// كل كتابة حفظ واحد في DbContext واحد، وكل رفض بسبب
    /// عربي صريح — لا تصحيح صامت ولا رقم مخترع.
    /// حدود معلنة: مطالبات مرآة الاتحاد القائم (ClaimId
    /// بصيغة L{سطر}) لا تُصحَّح هنا لأن مزامنة المرآة
    /// تعيد كتابة مبلغها من الجداول القائمة؛ تصحيحها من
    /// شاشة الاتحاد القائمة حتى توحيد الشاشتين.
    /// </summary>

    /// <summary>مكوّن رسوم عند إنشاء إصدار خطة.</summary>
    public sealed record OwnersFeeComponentInput(
        string Title,
        Plan4OwnersFundKind FundKind,
        decimal AmountPerPeriod);

    /// <summary>خطة رسوم بإصدارها الساري ومكوناته وإجماليه المشتق.</summary>
    public sealed record OwnersFeePlanSnapshot(
        Plan4OwnersFeePlan Plan,
        Plan4OwnersFeePlanVersion? CurrentVersion,
        IReadOnlyList<Plan4OwnersFeePlanComponent> Components,
        decimal VersionTotal);

    /// <summary>
    /// ملخص دخل صناديق الاتحاد: إيراد التحصيل وحده دخل،
    /// والتحويلات بين الصناديق حركة داخلية تُعرض منفصلة
    /// ولا تدخل الإيراد ولا المصروف أبدًا (مهمة 55).
    /// </summary>
    public sealed record OwnersFundIncomeSummary(
        decimal ReceiptCashIn,
        decimal FundExpensesOut,
        decimal InternalTransfers,
        decimal NetIncome)
    {
        /// <summary>أثر التحويلات على مجموع الصناديق: صفر دائمًا.</summary>
        public decimal TransferNetEffect => 0m;
    }

    /// <summary>تصنيف حركة صندوق لأغراض الدخل.</summary>
    public enum OwnersFundMovementClass
    {
        Income = 0,
        Expense = 1,
        InternalTransfer = 2,
        Opening = 3
    }

    public sealed class OwnersPeopleFundsFeePlanService
    {
        private readonly DbContext _context;
        private readonly Func<DateTime> _utcNow;

        public OwnersPeopleFundsFeePlanService(
            DbContext context,
            Func<DateTime>? utcNow = null)
        {
            _context = context
                ?? throw new ArgumentNullException(nameof(context));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        // ===================== 54: أشخاص وملكية =====================

        public async Task<Plan4OwnersPerson> AddPersonAsync(
            long associationId, string fullName,
            string? phone = null, string? email = null,
            string? identityReference = null,
            string? notes = null,
            CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            await RequireAssociationAsync(associationId,
                cancellationToken);
            var person = new Plan4OwnersPerson
            {
                AssociationId = associationId,
                FullName = RequireText(fullName, "اسم الشخص", 200),
                Phone = Clean(phone, "هاتف الشخص", 50),
                Email = Clean(email, "بريد الشخص", 200),
                IdentityReference = Clean(identityReference,
                    "مرجع هوية الشخص", 100),
                Notes = Clean(notes, "ملاحظات الشخص", 1000),
                IsActive = true
            };
            StampNew(person);
            _context.Set<Plan4OwnersPerson>().Add(person);
            await _context.SaveChangesAsync(cancellationToken);
            return person;
        }

        public async Task<IReadOnlyList<Plan4OwnersPerson>>
            ListPeopleAsync(long associationId,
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
                _context, associationId);
            return await _context.Set<Plan4OwnersPerson>()
                .Where(p => p.AssociationId == associationId)
                .OrderByDescending(p => p.IsActive)
                .ThenBy(p => p.FullName)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// تسجيل علاقة شخص بوحدة من تاريخ بسند موثق. يرفض
        /// تداخل علاقة الشخص نفسه بالوحدة والدور نفسه،
        /// وتجاوز مجموع نسب الملاك المفتوحة 100%.
        /// </summary>
        public async Task<Plan4OwnersUnitOwnership>
            RecordOwnershipAsync(
                long associationId, long unitId, long personId,
                Plan4OwnersOwnershipRole role,
                decimal? sharePercent, DateOnly fromDate,
                string documentType, string documentReference,
                DateOnly? documentDate = null,
                string? notes = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var ownership = await BuildOwnershipAsync(
                associationId, unitId, personId, role,
                sharePercent, fromDate, documentType,
                documentReference, documentDate, notes,
                cancellationToken);
            _context.Set<Plan4OwnersUnitOwnership>()
                .Add(ownership);
            await SyncUnitOwnerMirrorAsync(unitId,
                cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return ownership;
        }

        /// <summary>
        /// نقل ملكية موثق: إغلاق صف المالك القائم قبل يوم
        /// النقل وفتح صف المالك الجديد من يوم النقل بسند
        /// النقل، في حفظ واحد. لا نقل بلا سند، ولا بتاريخ
        /// لا يلي بدء الملكية القائمة.
        /// </summary>
        public async Task<Plan4OwnersUnitOwnership>
            TransferOwnershipAsync(
                long associationId, long unitId,
                long currentOwnershipId, long newPersonId,
                DateOnly transferDate, decimal sharePercent,
                string documentType, string documentReference,
                DateOnly? documentDate = null,
                string? notes = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            RequireDate(transferDate, "تاريخ نقل الملكية");
            var current = await _context
                .Set<Plan4OwnersUnitOwnership>()
                .FirstOrDefaultAsync(o =>
                    o.Id == currentOwnershipId
                    && o.AssociationId == associationId
                    && o.UnitId == unitId, cancellationToken)
                ?? throw Fail("صف الملكية القائم غير موجود " +
                              "لهذه الوحدة في هذا الاتحاد.");
            if (current.ToDate != null)
                throw Fail("صف الملكية هذا مغلق أصلًا — " +
                           "النقل من الملكية المفتوحة فقط.");
            if (current.Role != Plan4OwnersOwnershipRole.Owner
                && current.Role
                    != Plan4OwnersOwnershipRole.CoOwner)
                throw Fail("النقل لعلاقة مالك/شريك فقط، " +
                           "لا مستأجر أو وكيل.");
            if (current.PersonId == newPersonId)
                throw Fail("المالك الجديد هو المالك القائم نفسه.");
            if (transferDate <= current.FromDate)
                throw Fail("تاريخ النقل يجب أن يلي بدء " +
                           "الملكية القائمة.");
            var next = await BuildOwnershipAsync(
                associationId, unitId, newPersonId, current.Role,
                sharePercent, transferDate, documentType,
                documentReference, documentDate, notes,
                cancellationToken, excludeOwnershipId: current.Id);
            current.ToDate = transferDate.AddDays(-1);
            Touch(current);
            _context.Set<Plan4OwnersUnitOwnership>().Add(next);
            await SyncUnitOwnerMirrorAsync(unitId,
                cancellationToken, pending: next);
            await _context.SaveChangesAsync(cancellationToken);
            return next;
        }

        public async Task<IReadOnlyList<Plan4OwnersUnitOwnership>>
            ListOwnershipHistoryAsync(long associationId,
                long? unitId = null,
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
                _context, associationId);
            var query = _context.Set<Plan4OwnersUnitOwnership>()
                .Where(o => o.AssociationId == associationId);
            if (unitId != null)
                query = query.Where(o => o.UnitId == unitId.Value);
            return await query
                .OrderBy(o => o.UnitId)
                .ThenBy(o => o.FromDate)
                .ThenBy(o => o.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>علاقات الوحدة السارية في تاريخ بعينه.</summary>
        public async Task<IReadOnlyList<Plan4OwnersUnitOwnership>>
            OwnershipAtAsync(long unitId, DateOnly date,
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
            OwnersBoardAccess.RequirePlan4Unit(_context, unitId);
            return await _context.Set<Plan4OwnersUnitOwnership>()
                .Where(o => o.UnitId == unitId
                    && o.FromDate <= date
                    && (o.ToDate == null || o.ToDate >= date))
                .OrderBy(o => o.Role)
                .ThenBy(o => o.FromDate)
                .ToListAsync(cancellationToken);
        }

        private async Task<Plan4OwnersUnitOwnership>
            BuildOwnershipAsync(
                long associationId, long unitId, long personId,
                Plan4OwnersOwnershipRole role,
                decimal? sharePercent, DateOnly fromDate,
                string documentType, string documentReference,
                DateOnly? documentDate, string? notes,
                CancellationToken cancellationToken,
                long? excludeOwnershipId = null)
        {
            if (!Enum.IsDefined(role))
                throw Fail("دور الشخص في الوحدة غير معروف.");
            RequireDate(fromDate, "تاريخ بدء العلاقة بالوحدة");
            bool ownerRole =
                role == Plan4OwnersOwnershipRole.Owner
                || role == Plan4OwnersOwnershipRole.CoOwner;
            if (ownerRole && sharePercent == null)
                throw Fail("نسبة الملكية مطلوبة للمالك والشريك.");
            if (sharePercent != null
                && (sharePercent <= 0m || sharePercent > 100m
                    || sharePercent != Math.Round(
                        sharePercent.Value, 4)))
                throw Fail("نسبة الملكية أكبر من صفر ولا " +
                           "تتجاوز 100 بأربع خانات عشرية " +
                           "على الأكثر.");
            await RequireAssociationAsync(associationId,
                cancellationToken);
            var unit = await RequireUnitAsync(unitId,
                cancellationToken);
            if (unit.AssociationId != associationId)
                throw Fail("الوحدة ليست من اتحاد الملكية نفسه.");
            var person = await _context.Set<Plan4OwnersPerson>()
                .FirstOrDefaultAsync(p => p.Id == personId,
                    cancellationToken)
                ?? throw Fail("الشخص غير موجود.");
            if (person.AssociationId != associationId)
                throw Fail("الشخص ليس من اتحاد الملكية نفسه.");
            if (!person.IsActive)
                throw Fail("الشخص غير نشط — فعّله قبل ربطه " +
                           "بوحدة.");

            var unitRows = await _context
                .Set<Plan4OwnersUnitOwnership>()
                .Where(o => o.UnitId == unitId
                    && (excludeOwnershipId == null
                        || o.Id != excludeOwnershipId.Value))
                .ToListAsync(cancellationToken);
            bool overlap = unitRows.Any(o =>
                o.PersonId == personId && o.Role == role
                && o.FromDate <= (o.ToDate ?? DateOnly.MaxValue)
                && fromDate <= (o.ToDate ?? DateOnly.MaxValue)
                && (o.ToDate == null || o.ToDate >= fromDate));
            if (overlap)
                throw Fail("للشخص علاقة قائمة بالوحدة والدور " +
                           "نفسهما في هذه الفترة — أغلقها " +
                           "أولًا أو صحّح التاريخ.");
            if (ownerRole)
            {
                decimal openShare = unitRows
                    .Where(o => o.ToDate == null
                        && (o.Role
                                == Plan4OwnersOwnershipRole.Owner
                            || o.Role
                                == Plan4OwnersOwnershipRole
                                    .CoOwner))
                    .Sum(o => o.SharePercent ?? 0m);
                if (openShare + (sharePercent ?? 0m) > 100m)
                    throw Fail("مجموع نسب الملاك المفتوحة " +
                               $"للوحدة {openShare:0.####}% " +
                               "وإضافة " +
                               $"{sharePercent:0.####}% " +
                               "تتجاوز 100%.");
            }
            var ownership = new Plan4OwnersUnitOwnership
            {
                AssociationId = associationId,
                UnitId = unitId,
                PersonId = personId,
                Role = role,
                SharePercent = sharePercent,
                FromDate = fromDate,
                DocumentType = RequireText(documentType,
                    "نوع سند الملكية", 100),
                DocumentReference = RequireText(
                    documentReference, "مرجع سند الملكية", 200),
                DocumentDate = documentDate,
                Notes = Clean(notes, "ملاحظات الملكية", 1000)
            };
            StampNew(ownership);
            return ownership;
        }

        /// <summary>
        /// مرآة عرض فقط: OwnerName على الوحدة = مالكها
        /// المفتوح الأكبر نسبة (عند تساوٍ الأقدم بدءًا).
        /// التاريخ الحقيقي في صفوف الملكية وحدها.
        /// </summary>
        private async Task SyncUnitOwnerMirrorAsync(long unitId,
            CancellationToken cancellationToken,
            Plan4OwnersUnitOwnership? pending = null)
        {
            var unit = await RequireUnitAsync(unitId,
                cancellationToken);
            var rows = await _context
                .Set<Plan4OwnersUnitOwnership>()
                .Where(o => o.UnitId == unitId
                    && o.ToDate == null
                    && (o.Role == Plan4OwnersOwnershipRole.Owner
                        || o.Role
                            == Plan4OwnersOwnershipRole.CoOwner))
                .ToListAsync(cancellationToken);
            if (pending != null
                && (pending.Role
                        == Plan4OwnersOwnershipRole.Owner
                    || pending.Role
                        == Plan4OwnersOwnershipRole.CoOwner))
                rows.Add(pending);
            var current = rows
                .OrderByDescending(o => o.SharePercent ?? 0m)
                .ThenBy(o => o.FromDate)
                .FirstOrDefault();
            if (current == null)
                return;
            var person = await _context.Set<Plan4OwnersPerson>()
                .FirstOrDefaultAsync(p =>
                    p.Id == current.PersonId, cancellationToken);
            if (person == null)
                return;
            unit.OwnerName = person.FullName;
            unit.RowVersion++;
            unit.UpdatedAtUtc = _utcNow();
        }

        // ===================== 55: صناديق وحسابات ومحضر =====================

        /// <summary>
        /// تسجيل افتتاحي صندوق بمحضر. الصف سند لا يُعدَّل؛
        /// استبدال قائم يربط الجديد به. افتتاحي الصندوق
        /// نفسه يُضبط لمبلغ المحضر عند التسجيل، وأي ضبط
        /// لاحق من طبقة التصنيف يظهر فرقًا معلنًا في
        /// <see cref="LatestOpeningRecordAsync"/> مقابل
        /// الصندوق — لا يُخفى.
        /// </summary>
        public async Task<Plan4OwnersFundOpeningRecord>
            RecordFundOpeningAsync(
                long associationId, Plan4OwnersFundKind fundKind,
                decimal amount, DateOnly openingDate,
                string minutesReference, DateOnly minutesDate,
                string recordedBy, string? notes = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            RequireFundKind(fundKind);
            RequireMoney(amount, "الرصيد الافتتاحي بمحضر",
                allowZero: true,
                allowNegative:
                    fundKind == Plan4OwnersFundKind.Operating);
            if (fundKind != Plan4OwnersFundKind.Operating
                && amount < 0m)
                throw Fail("الصندوق المقيّد (احتياطي/وديعة) " +
                           "لا يفتتح برصيد سالب ولو بمحضر.");
            RequireDate(openingDate, "تاريخ الافتتاحي");
            RequireDate(minutesDate, "تاريخ محضر الافتتاحي");
            await RequireAssociationAsync(associationId,
                cancellationToken);
            var fund = await _context.Set<Plan4OwnersFund>()
                .FirstOrDefaultAsync(f =>
                    f.AssociationId == associationId
                    && f.FundKind == fundKind, cancellationToken)
                ?? throw Fail("الصندوق غير موجود لهذا الاتحاد.");
            var previous = await LatestOpeningRecordAsync(
                associationId, fundKind, cancellationToken);
            var record = new Plan4OwnersFundOpeningRecord
            {
                AssociationId = associationId,
                FundKind = fundKind,
                Amount = amount,
                OpeningDate = openingDate,
                MinutesReference = RequireText(minutesReference,
                    "مرجع محضر الافتتاحي", 200),
                MinutesDate = minutesDate,
                RecordedBy = RequireText(recordedBy,
                    "من سجّل الافتتاحي", 200),
                SupersedesRecordId = previous?.Id,
                Notes = Clean(notes, "ملاحظات الافتتاحي", 1000)
            };
            StampNew(record);
            _context.Set<Plan4OwnersFundOpeningRecord>()
                .Add(record);
            fund.OpeningBalance = amount;
            fund.RowVersion++;
            fund.UpdatedAtUtc = _utcNow();
            await _context.SaveChangesAsync(cancellationToken);
            return record;
        }

        public async Task<Plan4OwnersFundOpeningRecord?>
            LatestOpeningRecordAsync(long associationId,
                Plan4OwnersFundKind fundKind,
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
                _context, associationId);
            return await _context.Set<Plan4OwnersFundOpeningRecord>()
                .Where(r => r.AssociationId == associationId
                    && r.FundKind == fundKind)
                .OrderByDescending(r => r.OpeningDate)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<
            Plan4OwnersFundOpeningRecord>>
            ListOpeningRecordsAsync(long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersFundOpeningRecord>()
                .Where(r => r.AssociationId == associationId)
                .OrderBy(r => r.FundKind)
                .ThenBy(r => r.OpeningDate)
                .ThenBy(r => r.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// ربط صندوق بحساب بنكي/نقدي من تاريخ. حساب أساسي
        /// مفتوح واحد لكل صندوق؛ ربط الحساب نفسه بالصندوق
        /// نفسه مفتوحًا مرتين مرفوض.
        /// </summary>
        public async Task<Plan4OwnersFundAccountLink>
            LinkFundAccountAsync(
                long associationId, Plan4OwnersFundKind fundKind,
                long bankAccountId, bool isPrimary,
                DateOnly fromDate, string? notes = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            RequireFundKind(fundKind);
            RequireDate(fromDate, "تاريخ ربط الحساب بالصندوق");
            await RequireAssociationAsync(associationId,
                cancellationToken);
            var account = await _context
                .Set<Plan4OwnersBankAccount>()
                .FirstOrDefaultAsync(a => a.Id == bankAccountId,
                    cancellationToken)
                ?? throw Fail("الحساب البنكي/النقدي غير موجود.");
            if (account.AssociationId != associationId)
                throw Fail("الحساب ليس من اتحاد الصندوق نفسه.");
            var open = await _context
                .Set<Plan4OwnersFundAccountLink>()
                .Where(l => l.AssociationId == associationId
                    && l.FundKind == fundKind
                    && l.ToDate == null)
                .ToListAsync(cancellationToken);
            if (open.Any(l => l.BankAccountId == bankAccountId))
                throw Fail("الحساب مربوط بهذا الصندوق أصلًا " +
                           "ربطًا مفتوحًا.");
            if (isPrimary && open.Any(l => l.IsPrimary))
                throw Fail("للصندوق حساب أساسي مفتوح أصلًا — " +
                           "أغلق ربطه أولًا قبل تعيين أساسي " +
                           "جديد.");
            var link = new Plan4OwnersFundAccountLink
            {
                AssociationId = associationId,
                FundKind = fundKind,
                BankAccountId = bankAccountId,
                IsPrimary = isPrimary,
                FromDate = fromDate,
                Notes = Clean(notes, "ملاحظات ربط الحساب", 500)
            };
            StampNew(link);
            _context.Set<Plan4OwnersFundAccountLink>().Add(link);
            await _context.SaveChangesAsync(cancellationToken);
            return link;
        }

        public async Task<Plan4OwnersFundAccountLink>
            CloseFundAccountLinkAsync(long linkId, DateOnly toDate,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (linkId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            RequireDate(toDate, "تاريخ إغلاق ربط الحساب");
            var link = await _context
                .Set<Plan4OwnersFundAccountLink>()
                .FirstOrDefaultAsync(l => l.Id == linkId,
                    cancellationToken)
                ?? throw Fail("ربط الحساب بالصندوق غير موجود.");
            if (link.ToDate != null)
                throw Fail("ربط الحساب مغلق أصلًا.");
            if (toDate < link.FromDate)
                throw Fail("تاريخ إغلاق الربط قبل تاريخ بدئه.");
            link.ToDate = toDate;
            Touch(link);
            await _context.SaveChangesAsync(cancellationToken);
            return link;
        }

        public async Task<IReadOnlyList<Plan4OwnersFundAccountLink>>
            ListFundAccountLinksAsync(long associationId,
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
                _context, associationId);
            return await _context.Set<Plan4OwnersFundAccountLink>()
                .Where(l => l.AssociationId == associationId)
                .OrderBy(l => l.FundKind)
                .ThenByDescending(l => l.IsPrimary)
                .ThenBy(l => l.FromDate)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// تصنيف حركة صندوق للدخل: التحويل بين صندوقين
        /// حركة داخلية لا إيراد ولا مصروف مهما كان اتجاهه.
        /// </summary>
        public static OwnersFundMovementClass Classify(
            string movementKind) => movementKind switch
            {
                "receipt" => OwnersFundMovementClass.Income,
                "expense" => OwnersFundMovementClass.Expense,
                "transfer" =>
                    OwnersFundMovementClass.InternalTransfer,
                "opening" => OwnersFundMovementClass.Opening,
                _ => throw Fail(
                    $"نوع حركة صندوق غير معروف: {movementKind}.")
            };

        /// <summary>
        /// ملخص دخل الفترة من جداول Plan4: نقد إيصالات
        /// قائمة (غير معكوسة) إيرادًا، ومصروفات صناديق
        /// مصروفًا، وتحويلات داخلية منفصلة لا تدخل صافي
        /// الدخل. الافتتاحي ليس دخل فترة.
        /// </summary>
        public async Task<OwnersFundIncomeSummary>
            FundIncomeSummaryAsync(long associationId,
                DateOnly fromDate, DateOnly toDate,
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
                _context, associationId);
            RequireDate(fromDate, "تاريخ بدء ملخص الدخل");
            RequireDate(toDate, "تاريخ نهاية ملخص الدخل");
            if (toDate < fromDate)
                throw Fail("نهاية فترة ملخص الدخل قبل بدايتها.");
            decimal receiptCash = await _context
                .Set<Plan4OwnersReceipt>()
                .Where(r => r.AssociationId == associationId
                    && r.Status
                        == Plan4OwnersReceiptStatus.Posted
                    && r.ReceiptDate >= fromDate
                    && r.ReceiptDate <= toDate)
                .SumAsync(r => (decimal?)r.Amount,
                    cancellationToken) ?? 0m;
            decimal expenses = await _context
                .Set<Plan4OwnersFundExpense>()
                .Where(e => e.AssociationId == associationId
                    && e.ExpenseDate >= fromDate
                    && e.ExpenseDate <= toDate)
                .SumAsync(e => (decimal?)e.Amount,
                    cancellationToken) ?? 0m;
            decimal transfers = await _context
                .Set<Plan4OwnersFundTransfer>()
                .Where(t => t.AssociationId == associationId
                    && t.TransferDate >= fromDate
                    && t.TransferDate <= toDate)
                .SumAsync(t => (decimal?)t.Amount,
                    cancellationToken) ?? 0m;
            return new OwnersFundIncomeSummary(
                receiptCash, expenses, transfers,
                receiptCash - expenses);
        }

        // ===================== 56: خطط رسوم وإصدارات =====================

        /// <summary>
        /// إنشاء خطة رسوم بإصدارها الأول المعتمد ومكوناته
        /// في حفظ واحد. لا إصدار معتمد بلا سند قرار: قرار
        /// محفوظ أو مرجع قرار مكتوب، ومن اعتمد ومتى.
        /// </summary>
        public async Task<OwnersFeePlanSnapshot>
            CreateFeePlanAsync(
                long associationId, string title,
                Plan4OwnersFundKind fundKind,
                Plan4OwnersFeePlanFrequency frequency,
                Plan4OwnersFeePlanBasis basis,
                IReadOnlyList<OwnersFeeComponentInput> components,
                DateOnly effectiveFrom,
                string? resolutionReference, long? resolutionId,
                string approvedBy, DateOnly approvedOn,
                string? notes = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            RequireFundKind(fundKind);
            if (!Enum.IsDefined(frequency)
                || !Enum.IsDefined(basis))
                throw Fail("دورية خطة الرسوم أو أساس " +
                           "توزيعها غير معروف.");
            await RequireAssociationAsync(associationId,
                cancellationToken);
            await RequireResolutionAsync(associationId,
                resolutionReference, resolutionId, approvedBy,
                approvedOn, cancellationToken);
            var plan = new Plan4OwnersFeePlan
            {
                AssociationId = associationId,
                Title = RequireText(title, "عنوان خطة الرسوم",
                    200),
                FundKind = fundKind,
                Frequency = frequency,
                Basis = basis,
                IsActive = true,
                Notes = Clean(notes, "ملاحظات خطة الرسوم", 1000)
            };
            StampNew(plan);
            _context.Set<Plan4OwnersFeePlan>().Add(plan);
            await _context.SaveChangesAsync(cancellationToken);
            try
            {
                var version = await AddVersionCoreAsync(plan, 1,
                    components, effectiveFrom,
                    resolutionReference, resolutionId, approvedBy,
                    approvedOn, cancellationToken);
                await _context.SaveChangesAsync(
                    cancellationToken);
                return await SnapshotAsync(plan, version,
                    cancellationToken);
            }
            catch
            {
                // خطة بلا إصدار لا تبقى نصف منشأة.
                _context.Set<Plan4OwnersFeePlan>().Remove(plan);
                await _context.SaveChangesAsync(
                    cancellationToken);
                throw;
            }
        }

        /// <summary>
        /// إصدار جديد لخطة قائمة بسند قرار: يُلغي سريان
        /// الإصدار المعتمد القائم قبل يوم السريان الجديد
        /// ويحفظ مكوناته كما هي تاريخًا.
        /// </summary>
        public async Task<OwnersFeePlanSnapshot>
            AddFeePlanVersionAsync(
                long feePlanId,
                IReadOnlyList<OwnersFeeComponentInput> components,
                DateOnly effectiveFrom,
                string? resolutionReference, long? resolutionId,
                string approvedBy, DateOnly approvedOn,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (feePlanId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            var plan = await _context.Set<Plan4OwnersFeePlan>()
                .FirstOrDefaultAsync(p => p.Id == feePlanId,
                    cancellationToken)
                ?? throw Fail("خطة الرسوم غير موجودة.");
            if (!plan.IsActive)
                throw Fail("خطة الرسوم موقوفة — لا إصدار " +
                           "جديد لها حتى تُفعَّل.");
            await RequireResolutionAsync(plan.AssociationId,
                resolutionReference, resolutionId, approvedBy,
                approvedOn, cancellationToken);
            var versions = await _context
                .Set<Plan4OwnersFeePlanVersion>()
                .Where(v => v.FeePlanId == feePlanId)
                .ToListAsync(cancellationToken);
            var current = versions
                .Where(v => v.Status
                    == Plan4OwnersFeePlanVersionStatus.Approved)
                .OrderByDescending(v => v.EffectiveFrom)
                .FirstOrDefault();
            if (current != null
                && effectiveFrom <= current.EffectiveFrom)
                throw Fail("سريان الإصدار الجديد يجب أن يلي " +
                           "سريان الإصدار المعتمد القائم " +
                           $"({current.EffectiveFrom:yyyy-MM-dd}).");
            int floor = versions.Count == 0
                ? 1
                : versions.Max(v => v.VersionNumber) + 1;
            long companyId = await _context
                .Set<Plan4OwnersAssociation>()
                .Where(a => a.Id == plan.AssociationId)
                .Select(a => a.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);
            int nextNumber = checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, companyId,
                    $"owners-fee-plan-version:{feePlanId}",
                    0, floor, cancellationToken));
            if (current != null)
            {
                current.Status =
                    Plan4OwnersFeePlanVersionStatus.Superseded;
                current.EffectiveTo =
                    effectiveFrom.AddDays(-1);
                Touch(current);
            }
            var version = await AddVersionCoreAsync(plan,
                nextNumber, components, effectiveFrom,
                resolutionReference, resolutionId, approvedBy,
                approvedOn, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return await SnapshotAsync(plan, version,
                cancellationToken);
        }

        public async Task<IReadOnlyList<OwnersFeePlanSnapshot>>
            ListFeePlansAsync(long associationId,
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
                _context, associationId);
            var plans = await _context.Set<Plan4OwnersFeePlan>()
                .Where(p => p.AssociationId == associationId)
                .OrderByDescending(p => p.IsActive)
                .ThenBy(p => p.Title)
                .ToListAsync(cancellationToken);
            var result = new List<OwnersFeePlanSnapshot>();
            foreach (var plan in plans)
            {
                var version = await CurrentVersionAsync(plan.Id,
                    cancellationToken);
                result.Add(await SnapshotAsync(plan, version,
                    cancellationToken));
            }
            return result;
        }

        /// <summary>إصدار الخطة الساري في تاريخ (معتمد أو ملغي السريان لاحقًا).</summary>
        public async Task<Plan4OwnersFeePlanVersion?>
            FeePlanVersionAtAsync(long feePlanId, DateOnly date,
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
            OwnersBoardAccess.RequirePlan4FeePlan(_context, feePlanId);
            return await _context.Set<Plan4OwnersFeePlanVersion>()
                .Where(v => v.FeePlanId == feePlanId
                    && v.Status
                        != Plan4OwnersFeePlanVersionStatus.Draft
                    && v.EffectiveFrom <= date
                    && (v.EffectiveTo == null
                        || v.EffectiveTo >= date))
                .OrderByDescending(v => v.EffectiveFrom)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<Plan4OwnersFeePlanVersion>>
            ListFeePlanVersionsAsync(long feePlanId,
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
            OwnersBoardAccess.RequirePlan4FeePlan(_context, feePlanId);
            return await _context.Set<Plan4OwnersFeePlanVersion>()
                .Where(v => v.FeePlanId == feePlanId)
                .OrderBy(v => v.VersionNumber)
                .ToListAsync(cancellationToken);
        }

        private async Task<Plan4OwnersFeePlanVersion>
            AddVersionCoreAsync(
                Plan4OwnersFeePlan plan, int versionNumber,
                IReadOnlyList<OwnersFeeComponentInput> components,
                DateOnly effectiveFrom,
                string? resolutionReference, long? resolutionId,
                string approvedBy, DateOnly approvedOn,
                CancellationToken cancellationToken)
        {
            RequireDate(effectiveFrom, "تاريخ سريان إصدار الخطة");
            if (components == null || components.Count == 0)
                throw Fail("إصدار خطة الرسوم يحتاج مكوّنًا " +
                           "واحدًا على الأقل.");
            var seen = new HashSet<string>(
                StringComparer.Ordinal);
            foreach (var component in components)
            {
                RequireFundKind(component.FundKind);
                RequireMoney(component.AmountPerPeriod,
                    "مبلغ مكوّن الرسوم لكل فترة");
                string title = RequireText(component.Title,
                    "عنوان مكوّن الرسوم", 200);
                if (!seen.Add(
                        title + "|" + (int)component.FundKind))
                    throw Fail("مكوّن رسوم مكرر في الإصدار " +
                               $"نفسه: {title}.");
            }
            var version = new Plan4OwnersFeePlanVersion
            {
                AssociationId = plan.AssociationId,
                FeePlanId = plan.Id,
                VersionNumber = versionNumber,
                EffectiveFrom = effectiveFrom,
                Status =
                    Plan4OwnersFeePlanVersionStatus.Approved,
                ResolutionId = resolutionId,
                ResolutionReference = Clean(resolutionReference,
                    "مرجع قرار خطة الرسوم", 200),
                ApprovedBy = RequireText(approvedBy,
                    "من اعتمد إصدار خطة الرسوم", 200),
                ApprovedOn = approvedOn
            };
            StampNew(version);
            _context.Set<Plan4OwnersFeePlanVersion>().Add(version);
            await _context.SaveChangesAsync(cancellationToken);
            int sort = 0;
            foreach (var component in components)
            {
                var row = new Plan4OwnersFeePlanComponent
                {
                    AssociationId = plan.AssociationId,
                    FeePlanVersionId = version.Id,
                    Title = component.Title.Trim(),
                    FundKind = component.FundKind,
                    AmountPerPeriod = component.AmountPerPeriod,
                    SortOrder = sort++
                };
                StampNew(row);
                _context.Set<Plan4OwnersFeePlanComponent>()
                    .Add(row);
            }
            return version;
        }

        private async Task RequireResolutionAsync(
            long associationId, string? resolutionReference,
            long? resolutionId, string approvedBy,
            DateOnly approvedOn,
            CancellationToken cancellationToken)
        {
            RequireDate(approvedOn, "تاريخ اعتماد إصدار الخطة");
            RequireText(approvedBy,
                "من اعتمد إصدار خطة الرسوم", 200);
            if (resolutionId == null
                && string.IsNullOrWhiteSpace(resolutionReference))
                throw Fail("إصدار خطة الرسوم المعتمد يحتاج " +
                           "سند قرار: قرار جمعية محفوظ أو " +
                           "مرجع قرار مكتوب.");
            if (resolutionId != null)
            {
                var resolution = await _context
                    .Set<Plan4OwnersResolution>()
                    .FirstOrDefaultAsync(r =>
                        r.Id == resolutionId.Value,
                        cancellationToken)
                    ?? throw Fail("قرار الجمعية المسند إليه " +
                                  "إصدار الخطة غير موجود.");
                var meeting = await _context
                    .Set<Plan4OwnersMeeting>()
                    .FirstOrDefaultAsync(m =>
                        m.Id == resolution.MeetingId,
                        cancellationToken);
                if (meeting == null
                    || meeting.AssociationId != associationId)
                    throw Fail("قرار الجمعية ليس من اتحاد " +
                               "خطة الرسوم نفسه.");
                if (resolution.Status
                    != Plan4OwnersResolutionStatus.Adopted)
                    throw Fail("سند إصدار الخطة قرار معتمد " +
                               "فقط — هذا القرار غير معتمد.");
            }
        }

        private async Task<Plan4OwnersFeePlanVersion?>
            CurrentVersionAsync(long feePlanId,
                CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersFeePlanVersion>()
                .Where(v => v.FeePlanId == feePlanId
                    && v.Status
                        == Plan4OwnersFeePlanVersionStatus
                            .Approved)
                .OrderByDescending(v => v.EffectiveFrom)
                .FirstOrDefaultAsync(cancellationToken);

        private async Task<OwnersFeePlanSnapshot> SnapshotAsync(
            Plan4OwnersFeePlan plan,
            Plan4OwnersFeePlanVersion? version,
            CancellationToken cancellationToken)
        {
            if (version == null)
                return new OwnersFeePlanSnapshot(plan, null,
                    Array.Empty<Plan4OwnersFeePlanComponent>(), 0m);
            var components = await _context
                .Set<Plan4OwnersFeePlanComponent>()
                .Where(c => c.FeePlanVersionId == version.Id)
                .OrderBy(c => c.SortOrder)
                .ToListAsync(cancellationToken);
            return new OwnersFeePlanSnapshot(plan, version,
                components,
                components.Sum(c => c.AmountPerPeriod));
        }

        // ===================== 56: إشعار تصحيح =====================

        /// <summary>
        /// إصدار إشعار تصحيح مرقّم لمطالبة قائمة بسبب
        /// مكتوب. الإصدار وحده لا يغيّر المطالبة؛ التطبيق
        /// خطوة صريحة لاحقة.
        /// </summary>
        public async Task<Plan4OwnersFeeCorrectionNotice>
            IssueFeeCorrectionNoticeAsync(
                long associationId, long claimRowId,
                decimal correctedAmount, string reason,
                string issuedBy, DateOnly noticeDate,
                long? feePlanVersionId = null,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (associationId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            RequireMoney(correctedAmount,
                "المبلغ المصحَّح في إشعار التصحيح",
                allowZero: true);
            RequireDate(noticeDate, "تاريخ إشعار التصحيح");
            await RequireAssociationAsync(associationId,
                cancellationToken);
            var claim = await RequireClaimAsync(claimRowId,
                cancellationToken);
            if (claim.AssociationId != associationId)
                throw Fail("المطالبة ليست من اتحاد إشعار " +
                           "التصحيح نفسه.");
            if (claim.IsCancelled)
                throw Fail("مطالبة ملغاة لا تُصحَّح بإشعار.");
            if (IsMirrorClaimId(claim.ClaimId))
                throw Fail("مطالبة مرآة من جداول الاتحاد " +
                           "القائمة: تصحيحها من شاشة الاتحاد " +
                           "القائمة حتى لا تعيد المزامنة " +
                           "كتابة مبلغها فوق الإشعار.");
            if (correctedAmount == claim.Amount)
                throw Fail("المبلغ المصحَّح يساوي مبلغ " +
                           "المطالبة — لا تصحيح هنا.");
            if (feePlanVersionId != null)
            {
                var version = await _context
                    .Set<Plan4OwnersFeePlanVersion>()
                    .FirstOrDefaultAsync(v =>
                        v.Id == feePlanVersionId.Value,
                        cancellationToken)
                    ?? throw Fail("إصدار خطة الرسوم المسند " +
                                  "إليه الإشعار غير موجود.");
                if (version.AssociationId != associationId)
                    throw Fail("إصدار الخطة ليس من اتحاد " +
                               "الإشعار نفسه.");
            }
            bool openNotice = await _context
                .Set<Plan4OwnersFeeCorrectionNotice>()
                .AnyAsync(n => n.ClaimRowId == claimRowId
                    && n.Status
                        == Plan4OwnersFeeCorrectionNoticeStatus
                            .Issued, cancellationToken);
            if (openNotice)
                throw Fail("للمطالبة إشعار تصحيح صادر لم " +
                           "يُطبَّق بعد — طبّقه أو ألغه أولًا.");
            string number = await NextNoticeNumberAsync(
                associationId, noticeDate.Year,
                cancellationToken);
            var notice = new Plan4OwnersFeeCorrectionNotice
            {
                AssociationId = associationId,
                NoticeNumber = number,
                NoticeDate = noticeDate,
                FeePlanVersionId = feePlanVersionId,
                ClaimRowId = claimRowId,
                UnitId = claim.UnitId,
                Reason = RequireText(reason,
                    "سبب إشعار التصحيح", 500),
                OriginalAmount = claim.Amount,
                CorrectedAmount = correctedAmount,
                Status =
                    Plan4OwnersFeeCorrectionNoticeStatus.Issued,
                IssuedBy = RequireText(issuedBy,
                    "من أصدر إشعار التصحيح", 200)
            };
            StampNew(notice);
            _context.Set<Plan4OwnersFeeCorrectionNotice>()
                .Add(notice);
            await _context.SaveChangesAsync(cancellationToken);
            return notice;
        }

        /// <summary>
        /// تطبيق إشعار تصحيح: زيادة تولّد مطالبة تكميلية
        /// برقم الإشعار، ونقص يخفض المطالبة بقدر غير
        /// المسدد منها فقط والإشعار سند التخفيض حافظًا
        /// الأصلي والمصحَّح.
        /// </summary>
        public async Task<Plan4OwnersFeeCorrectionNotice>
            ApplyFeeCorrectionNoticeAsync(long noticeId,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (noticeId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Edit);
            var notice = await _context
                .Set<Plan4OwnersFeeCorrectionNotice>()
                .FirstOrDefaultAsync(n => n.Id == noticeId,
                    cancellationToken)
                ?? throw Fail("إشعار التصحيح غير موجود.");
            if (notice.Status
                != Plan4OwnersFeeCorrectionNoticeStatus.Issued)
                throw Fail("إشعار التصحيح ليس صادرًا قابلًا " +
                           "للتطبيق (مطبق أو ملغي).");
            var claim = await RequireClaimAsync(notice.ClaimRowId,
                cancellationToken);
            if (claim.IsCancelled)
                throw Fail("المطالبة أُلغيت بعد إصدار الإشعار " +
                           "— لا تطبيق عليها.");
            if (claim.Amount != notice.OriginalAmount)
                throw Fail("مبلغ المطالبة تغيّر بعد إصدار " +
                           "الإشعار — أعد إصدار إشعار على " +
                           "المبلغ القائم.");
            if (notice.Delta > 0m)
            {
                string title = "تصحيح رسوم بإشعار " +
                    notice.NoticeNumber + ": " + claim.Title;
                if (title.Length > 300)
                    title = title.Substring(0, 300);
                var supplementary = new Plan4OwnersClaim
                {
                    AssociationId = notice.AssociationId,
                    ClaimId = notice.NoticeNumber,
                    UnitId = claim.UnitId,
                    FundKind = claim.FundKind,
                    Title = title,
                    Amount = notice.Delta,
                    DueDate = notice.NoticeDate,
                    IssuedDate = notice.NoticeDate,
                    IsCancelled = false
                };
                StampNew(supplementary);
                _context.Set<Plan4OwnersClaim>()
                    .Add(supplementary);
                await _context.SaveChangesAsync(
                    cancellationToken);
                notice.AppliedClaimRowId = supplementary.Id;
            }
            else
            {
                decimal allocated = await _context
                    .Set<Plan4OwnersReceiptAllocation>()
                    .Where(a => a.ClaimId == claim.Id
                        && !a.IsReversed)
                    .SumAsync(a => (decimal?)a.Amount,
                        cancellationToken) ?? 0m;
                decimal remaining = claim.Amount - allocated;
                if (-notice.Delta > remaining)
                    throw Fail("نقص التصحيح " +
                               $"{-notice.Delta:0.00} يتجاوز " +
                               "غير المسدد من المطالبة " +
                               $"{remaining:0.00} — المسدد " +
                               "لا يُخفَّض بإشعار، ردّه دفعًا " +
                               "مقدمًا أو ردًّا صريحًا.");
                if (notice.CorrectedAmount == 0m)
                {
                    // صفر كامل: إلغاء بسند الإشعار، فمبلغ
                    // مطالبة صفر يخالف قيد المبلغ الموجب.
                    claim.IsCancelled = true;
                    claim.CancelReason =
                        "صُحّحت لصفر بإشعار " +
                        notice.NoticeNumber + ": " +
                        notice.Reason;
                }
                else
                    claim.Amount = notice.CorrectedAmount;
                Touch(claim);
            }
            notice.Status =
                Plan4OwnersFeeCorrectionNoticeStatus.Applied;
            Touch(notice);
            await _context.SaveChangesAsync(cancellationToken);
            return notice;
        }

        public async Task<Plan4OwnersFeeCorrectionNotice>
            CancelFeeCorrectionNoticeAsync(long noticeId,
                string cancelReason,
                CancellationToken cancellationToken = default)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                (noticeId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            OwnersSectionAccess.Require(
                OwnersSectionAction.Delete);
            var notice = await _context
                .Set<Plan4OwnersFeeCorrectionNotice>()
                .FirstOrDefaultAsync(n => n.Id == noticeId,
                    cancellationToken)
                ?? throw Fail("إشعار التصحيح غير موجود.");
            if (notice.Status
                != Plan4OwnersFeeCorrectionNoticeStatus.Issued)
                throw Fail("إشعار مطبق أو ملغي لا يُلغى — " +
                           "تصحيح المطبق بإشعار جديد.");
            notice.Status =
                Plan4OwnersFeeCorrectionNoticeStatus.Cancelled;
            notice.CancelReason = RequireText(cancelReason,
                "سبب إلغاء إشعار التصحيح", 500);
            Touch(notice);
            await _context.SaveChangesAsync(cancellationToken);
            return notice;
        }

        public async Task<IReadOnlyList<
            Plan4OwnersFeeCorrectionNotice>>
            ListFeeCorrectionNoticesAsync(long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersFeeCorrectionNotice>()
                .Where(n => n.AssociationId == associationId)
                .OrderByDescending(n => n.NoticeDate)
                .ThenByDescending(n => n.Id)
                .ToListAsync(cancellationToken);
        }

        private async Task<string> NextNoticeNumberAsync(
            long associationId, int year,
            CancellationToken cancellationToken)
        {
            string prefix = $"CN-{year}-";
            var numbers = await _context
                .Set<Plan4OwnersFeeCorrectionNotice>()
                .Where(n => n.AssociationId == associationId
                    && n.NoticeNumber.StartsWith(prefix))
                .Select(n => n.NoticeNumber)
                .ToListAsync(cancellationToken);
            int max = 0;
            foreach (string number in numbers)
                if (int.TryParse(number.Substring(prefix.Length),
                        out int sequence) && sequence > max)
                    max = sequence;
            // مهمة 46: حجز من التسلسلات؛ الأعلى القائم
            // بذرة أرضية فقط.
            long companyId = await _context
                .Set<Plan4OwnersAssociation>()
                .Where(a => a.Id == associationId)
                .Select(a => a.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);
            long reserved = await NumberSequenceAllocator
                .ReserveAsync(_context, companyId,
                    $"owners-fee-correction-notice:{associationId}",
                    year, max + 1L, cancellationToken);
            return prefix + reserved.ToString("000");
        }

        private static bool IsMirrorClaimId(string claimId) =>
            claimId.Length > 1 && claimId[0] == 'L'
            && claimId.Skip(1).All(char.IsDigit);

        // ===================== مساعدات =====================

        private async Task RequireAssociationAsync(
            long associationId,
            CancellationToken cancellationToken)
        {
            bool exists = await _context
                .Set<Plan4OwnersAssociation>()
                .AnyAsync(a => a.Id == associationId,
                    cancellationToken);
            if (!exists)
                throw Fail($"الاتحاد {associationId} غير موجود.");
        }

        private async Task<Plan4OwnersUnit> RequireUnitAsync(
            long unitId, CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersUnit>()
                .FirstOrDefaultAsync(u => u.Id == unitId,
                    cancellationToken)
            ?? throw Fail("الوحدة غير موجودة.");

        private async Task<Plan4OwnersClaim> RequireClaimAsync(
            long claimRowId,
            CancellationToken cancellationToken) =>
            await _context.Set<Plan4OwnersClaim>()
                .FirstOrDefaultAsync(c => c.Id == claimRowId,
                    cancellationToken)
            ?? throw Fail("المطالبة غير موجودة.");

        private void StampNew(Plan4OwnersEntity entity)
        {
            entity.RowVersion = 1;
            entity.CreatedAtUtc = _utcNow();
            entity.UpdatedAtUtc = _utcNow();
        }

        private void Touch(Plan4OwnersEntity entity)
        {
            entity.RowVersion++;
            entity.UpdatedAtUtc = _utcNow();
        }

        private static OwnersRepositoryException Fail(
            string message) => new(message);

        private static void RequireFundKind(
            Plan4OwnersFundKind kind)
        {
            if (!Enum.IsDefined(kind))
                throw Fail(
                    $"صندوق اتحاد ملاك غير معروف: {(int)kind}.");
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

        private static void RequireMoney(decimal value,
            string label, bool allowZero = false,
            bool allowNegative = false)
        {
            if (value != Math.Round(value, 2,
                    MidpointRounding.AwayFromZero))
                throw Fail($"{label} يجب أن يكون بقرشين " +
                           "عشريين تمامًا — لا تقريب صامت " +
                           "لمبلغ مالي.");
            if (!allowNegative && value < 0m)
                throw Fail($"{label} لا يكون سالبًا.");
            if (!allowZero && !allowNegative && value == 0m)
                throw Fail($"{label} يجب أن يكون أكبر من صفر.");
        }

        private static void RequireDate(DateOnly value,
            string label)
        {
            if (value == default)
                throw Fail($"{label} مطلوب — لا تاريخ " +
                           "افتراضي صامت.");
        }
    }
}
