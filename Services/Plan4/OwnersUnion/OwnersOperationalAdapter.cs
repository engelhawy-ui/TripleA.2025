using System.Collections.ObjectModel;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// سطر وحدة قائمة كما يعرضه قسم خطة 4: كودها وحالتها
    /// ومالكها ومساحتها ومعاملها ومشاركتها وسعرها إن وُجد.
    /// رقم هاتف المالك لا يعبر المحوّل: القسم لا يحتاجه،
    /// وبيانات الاتصال تبقى في شاشة الاتحاد القائمة.
    /// </summary>
    public sealed record OwnersOperationalUnitRow(
        int UnitId, string UnitKey, string UnitCode, string? Floor,
        string? OwnerName, string Status, decimal AreaSqm,
        decimal Coefficient, decimal DistributionWeight,
        bool ParticipatesInCharges, decimal? SalePrice)
    {
        /// <summary>عنوان الوحدة للعرض: الكود والمالك إن وُجد.</summary>
        public string Label => OwnerName == null
            ? UnitCode
            : $"{UnitCode} — {OwnerName}";
    }

    /// <summary>
    /// خطة رسوم دورية قائمة بموعدها التالي المشتق بمنطق
    /// الاتحاد القائم نفسه (OwnersUnionLogic) لا بحساب موازٍ.
    /// هي خطة رسوم مالية، وليست خطة صيانة وقائية — لا تُعرض
    /// في تبويب الصيانة ولا تُحوَّل إليه.
    /// DueOccurrenceCount بسقف توليد الضغطة الواحدة القائم
    /// (MaxPeriodsPerGeneration) وللنشطة فقط، كعرض الخدمة.
    /// </summary>
    public sealed record OwnersOperationalFeePlanRow(
        int FeePlanId, string Title, decimal AmountPerPeriod,
        string Basis, string Frequency, DateTime FirstDueDate,
        DateTime NextDueDate, int GeneratedCount,
        int DueOccurrenceCount, bool IsActive, string? Notes);

    /// <summary>
    /// مصروف ملغي من البيانات القائمة: يبقى ظاهرًا بسبب
    /// إلغائه خارج رصيد الصندوق، فلا يدخل قائمة مصروفات
    /// الصندوق (Expenses) حتى لا يختلف مجموعها عن المصروف
    /// الخارج من الصندوق فعلًا.
    /// </summary>
    public sealed record OwnersOperationalCancelledExpenseRow(
        int ExpenseId, string Category, string Title,
        decimal Amount, DateTime Date, string? Method,
        string? Reference, string? CancelReason,
        DateTime? CancelledAtUtc);

    /// <summary>
    /// لقطة قسم اتحاد الملاك في خطة 4 محوَّلة من البيانات
    /// التشغيلية القائمة، للقراءة فقط: لا دفتر قابل للحركة
    /// ولا أي كتابة — أي تسجيل جديد يبقى من شاشة الاتحاد
    /// القائمة وخدمتها. Summary هو ملخص الاتحاد القائم
    /// نفسه (OwnersUnionLogic.BuildSummary) فلا تنحرف أرقام
    /// القسم عن شاشة الإدارة القائمة، وNotes حدود التحويل
    /// الصريحة لتعرضها الشاشة كما هي.
    /// </summary>
    public sealed record OwnersOperationalSectionSnapshot(
        int AssociationId, string AssociationName, bool IsActive,
        DateTime AsOf,
        IReadOnlyList<OwnersOperationalUnitRow> Units,
        IReadOnlyDictionary<string, string> UnitLabels,
        IReadOnlyList<GovernanceMember> Members,
        IReadOnlyList<OwnersClaimSnapshot> Claims,
        IReadOnlyList<OwnersReceiptSnapshot> Receipts,
        IReadOnlyList<OwnersFundExpenseSnapshot> Expenses,
        IReadOnlyList<OwnersOperationalCancelledExpenseRow>
            CancelledExpenses,
        IReadOnlyList<OwnersFundBalance> FundBalances,
        IReadOnlyList<OwnersUnitPosition> UnitPositions,
        OwnersArrearsAging Arrears,
        IReadOnlyList<OwnersOperationalFeePlanRow> FeePlans,
        OwnersAssociationSummary Summary,
        IReadOnlyList<string> Notes);

    /// <summary>
    /// خطة 4 — موجة 4: محوّل بيانات اتحاد الملاك القائمة
    /// (اتحاد/وحدات/مطالبات بأسطرها وسداداتها/خطط رسوم/
    /// مصروفات، كما تحمّلها خدمة الاتحاد القائمة) إلى لقطات
    /// قسم خطة 4 للقراءة فقط. لا قاعدة بيانات هنا ولا حفظ
    /// ولا تعديل لأي كيان مُمرَّر: المستدعي يحمّل، والمحوّل
    /// يحوّل نسخًا ثابتة مرتبة ترتيبًا حتميًا.
    ///
    /// أمانة التحويل قبل اكتماله:
    /// - السداد القائم مربوط بسطر مطالبة بعينه، فيبقى
    ///   مخصصًا لسطره نفسه. لا يُعاد تشغيله إيصالًا في دفتر
    ///   الصناديق، لأن توزيع «أقدم مطالبة أولًا» قد ينقله
    ///   لمطالبة أخرى ويغيّر متبقي كل مطالبة وأعمارها.
    /// - البيانات القائمة بلا تصنيف صناديق، فكل المبالغ في
    ///   صندوق التشغيل والاحتياطي والوديعة صفر بمعنى «غير
    ///   مصنّف» لا بمعنى أنهما فارغان فعلًا، وبلا رصيد
    ///   افتتاحي مخترع: رصيد التشغيل هو رصيد صندوق الاتحاد
    ///   القائم (محصّل مسجل − مصروفات مسجلة) ولو سالبًا.
    /// - لا أرقام إيصالات مرقّمة ولا دفع مقدم في النظام
    ///   القائم: رقم اللقطة «PAY-معرّف السداد» معرّف مصدري
    ///   صريح، والدفع المقدم صفر دائمًا.
    /// - لا اجتماعات ولا قرارات ولا صيانة وقائية ولا أوامر
    ///   شغل في البيانات القائمة، فلا يخترع المحوّل منها
    ///   شيئًا؛ تبقى تبويباتها فارغة حتى تُسجَّل فعلًا.
    /// - عضو الحوكمة لكل وحدة بوزن مساحة×معامل من بياناتها،
    ///   والأهلية غير مسجلة قائمًا فتظهر مؤهلة افتراضيًا؛
    ///   لا يُبنى نصاب على ذلك قبل قرار لائحة الاتحاد.
    /// - AsOf لتاريخ الأعمار والمتأخر والمستحق من خطط
    ///   الرسوم فقط، وليس قطعًا تاريخيًا: اللقطة تحوّل كل
    ///   البيانات المُمرَّرة كما هي الآن.
    ///
    /// ما يجعل التحويل غامضًا أو مشوِّهًا يرفض بصوت عالٍ
    /// (اتحاد مختلط، معرّفات مكررة، سطر لوحدة غير مُمرَّرة،
    /// حالة مطالبة/مصروف مجهولة، مجموع أسطر لا يساوي إجمالي
    /// مطالبته، سداد على مطالبة ملغاة أو فوق متبقي سطره،
    /// فلوس بأكثر من قرشين) بدل إسقاطه أو تقريبه صامتًا.
    /// </summary>
    public static class OwnersOperationalAdapter
    {
        public static OwnersOperationalSectionSnapshot
            ToSectionSnapshot(
                OwnersAssociation association,
                IReadOnlyList<OwnersUnit> units,
                IReadOnlyList<OwnersCharge> charges,
                IReadOnlyList<OwnersFeePlan> feePlans,
                IReadOnlyList<OwnersExpense> expenses,
                DateTime asOf)
        {
            if (association == null)
                throw Fail("بيانات الاتحاد مطلوبة للتحويل.");
            if (units == null || charges == null
                || feePlans == null || expenses == null)
                throw Fail(
                    "قوائم الوحدات والمطالبات وخطط الرسوم " +
                    "والمصروفات كلها مطلوبة — مرّر قائمة فارغة " +
                    "لما لا يوجد، لا قيمة غائبة.");
            if (asOf == default)
                throw Fail(
                    "تاريخ لقطة قسم الاتحاد مطلوب — " +
                    "لا تاريخ افتراضي صامت.");
            if (association.Id <= 0)
                throw Fail(
                    "المحوّل لبيانات اتحاد محفوظة بمعرّف فعلي، " +
                    "لا لاتحاد لم يُحفظ بعد.");
            string associationName = RequireText(
                association.Name, "اسم الاتحاد");
            var day = asOf.Date;

            var unitRows = ConvertUnits(association.Id, units);
            var unitById = unitRows.ToDictionary(u => u.UnitId);
            var claims = new List<OwnersClaimSnapshot>();
            var receipts = new List<OwnersReceiptSnapshot>();
            ConvertCharges(association.Id, charges, unitById,
                claims, receipts);
            claims = claims
                .OrderBy(c => c.DueDate)
                .ThenBy(c => c.IssuedDate)
                .ThenBy(c => c.ClaimId, StringComparer.Ordinal)
                .ToList();
            receipts = receipts
                .OrderBy(r => r.Date)
                .ThenBy(r => r.Sequence)
                .ToList();

            var recordedExpenses = new List<OwnersFundExpenseSnapshot>();
            var cancelledExpenses =
                new List<OwnersOperationalCancelledExpenseRow>();
            ConvertExpenses(association.Id, expenses,
                recordedExpenses, cancelledExpenses);
            recordedExpenses = recordedExpenses
                .OrderBy(e => e.Date).ThenBy(e => e.Id).ToList();
            cancelledExpenses = cancelledExpenses
                .OrderBy(e => e.Date)
                .ThenBy(e => e.ExpenseId).ToList();

            var feePlanRows = ConvertFeePlans(
                association.Id, feePlans, day);

            // الملخص القائم نفسه مصدر الإجماليات والرصيد،
            // بعد تحقق المحوّل من سلامة ما سيقرأه.
            var summary = OwnersUnionLogic.BuildSummary(
                association, units, charges, expenses, day)
                with { AssociationName = associationName };

            return new OwnersOperationalSectionSnapshot(
                association.Id, associationName,
                association.IsActive, day,
                ReadOnly(unitRows),
                new ReadOnlyDictionary<string, string>(
                    unitRows.ToDictionary(
                        u => u.UnitKey, u => u.Label)),
                ReadOnly(unitRows.Select(u => new GovernanceMember(
                    u.UnitId, u.UnitCode, u.OwnerName,
                    u.DistributionWeight)).ToList()),
                ReadOnly(claims),
                ReadOnly(receipts),
                ReadOnly(recordedExpenses),
                ReadOnly(cancelledExpenses),
                ReadOnly(FundBalances(summary)),
                ReadOnly(UnitPositions(unitRows, claims, day)),
                OwnersArrearsAgingBuilder.Build(claims, day),
                ReadOnly(feePlanRows),
                summary,
                ReadOnly(Notes()));
        }

        // ---------- الوحدات والأعضاء ----------
        private static List<OwnersOperationalUnitRow> ConvertUnits(
            int associationId, IReadOnlyList<OwnersUnit> units)
        {
            var seenIds = new HashSet<int>();
            var seenCodes = new HashSet<string>(StringComparer.Ordinal);
            var rows = new List<OwnersOperationalUnitRow>();
            foreach (var unit in units)
            {
                if (unit == null)
                    throw Fail("قائمة الوحدات فيها وحدة غائبة.");
                if (unit.Id <= 0)
                    throw Fail(
                        "المحوّل لوحدات محفوظة بمعرّفات فعلية، " +
                        "لا لوحدة لم تُحفظ بعد.");
                if (unit.AssociationId != associationId)
                    throw Fail(
                        $"الوحدة «{unit.UnitCode}» تخص اتحادًا " +
                        "آخر — لا تُخلط بيانات اتحادين في لقطة واحدة.");
                if (!seenIds.Add(unit.Id))
                    throw Fail(
                        $"وحدة مكررة المعرّف في البيانات: {unit.Id}.");
                string code = RequireText(unit.UnitCode, "كود الوحدة");
                if (!seenCodes.Add(code))
                    throw Fail(
                        $"وحدتان بنفس الكود «{code}» في الاتحاد — " +
                        "صحّح الكود قبل العرض حتى لا تلتبس الوحدات.");
                if (!OwnersUnionConstants.UnitStatuses
                        .Contains(unit.Status))
                    throw Fail(
                        $"حالة الوحدة «{code}» غير معروفة: " +
                        $"{unit.Status}.");
                if (unit.AreaSqm < 0m || unit.Coefficient < 0m)
                    throw Fail(
                        $"مساحة الوحدة «{code}» أو معاملها سالب — " +
                        "صحّح البيانات قبل العرض.");
                if (unit.SalePrice.HasValue)
                    RequireMoney(unit.SalePrice.Value,
                        $"سعر الوحدة «{code}»", allowZero: false);
                rows.Add(new OwnersOperationalUnitRow(
                    unit.Id, UnitKey(unit.Id), code,
                    Clean(unit.Floor), Clean(unit.OwnerName),
                    unit.Status, unit.AreaSqm, unit.Coefficient,
                    unit.DistributionWeight,
                    unit.ParticipatesInCharges, unit.SalePrice));
            }
            return rows
                .OrderBy(u => u.UnitCode, StringComparer.Ordinal)
                .ThenBy(u => u.UnitId)
                .ToList();
        }

        // ---------- المطالبات والسدادات ----------
        private static void ConvertCharges(
            int associationId,
            IReadOnlyList<OwnersCharge> charges,
            IReadOnlyDictionary<int, OwnersOperationalUnitRow> unitById,
            List<OwnersClaimSnapshot> claims,
            List<OwnersReceiptSnapshot> receipts)
        {
            var seenChargeIds = new HashSet<int>();
            var seenLineIds = new HashSet<int>();
            var seenPaymentIds = new HashSet<int>();
            foreach (var charge in charges)
            {
                if (charge == null)
                    throw Fail("قائمة المطالبات فيها مطالبة غائبة.");
                if (charge.Id <= 0)
                    throw Fail(
                        "المحوّل لمطالبات محفوظة بمعرّفات فعلية، " +
                        "لا لمطالبة لم تُحفظ بعد.");
                if (charge.AssociationId != associationId)
                    throw Fail(
                        $"المطالبة «{charge.Title}» تخص اتحادًا " +
                        "آخر — لا تُخلط بيانات اتحادين في لقطة واحدة.");
                if (!seenChargeIds.Add(charge.Id))
                    throw Fail(
                        $"مطالبة مكررة المعرّف في البيانات: {charge.Id}.");
                string title = RequireText(
                    charge.Title, "عنوان المطالبة");
                bool cancelled = charge.Status switch
                {
                    OwnersUnionConstants.ChargeIssued => false,
                    OwnersUnionConstants.ChargeCancelled => true,
                    _ => throw Fail(
                        $"حالة المطالبة «{title}» غير معروفة: " +
                        $"{charge.Status}.")
                };
                RequireMoney(charge.TotalAmount,
                    $"إجمالي المطالبة «{title}»", allowZero: false);
                if (charge.DueDate == default
                    || charge.IssuedAtUtc == default)
                    throw Fail(
                        $"المطالبة «{title}» بلا تاريخ استحقاق " +
                        "أو إصدار — صحّح البيانات قبل العرض.");
                if (charge.Lines == null)
                    throw Fail(
                        $"أسطر المطالبة «{title}» غير محمّلة — " +
                        "حمّل الأسطر وسداداتها قبل التحويل.");

                string claimTitle = Clean(charge.PeriodLabel) == null
                    ? title
                    : $"{title} — {Clean(charge.PeriodLabel)}";
                decimal linesTotal = 0m;
                foreach (var line in charge.Lines)
                {
                    if (line == null)
                        throw Fail(
                            $"المطالبة «{title}» فيها سطر غائب.");
                    if (line.Id <= 0)
                        throw Fail(
                            "المحوّل لأسطر مطالبات محفوظة " +
                            "بمعرّفات فعلية، لا لسطر لم يُحفظ بعد.");
                    if (!seenLineIds.Add(line.Id))
                        throw Fail(
                            $"سطر مطالبة مكرر المعرّف: {line.Id}.");
                    if (line.ChargeId != 0
                        && line.ChargeId != charge.Id)
                        throw Fail(
                            $"السطر {line.Id} مربوط بمطالبة أخرى " +
                            "غير التي ورد تحتها — صحّح التحميل.");
                    if (!unitById.TryGetValue(line.UnitId, out var unit))
                        throw Fail(
                            $"سطر المطالبة «{title}» لوحدة " +
                            $"{line.UnitId} غير مُمرَّرة — مرّر " +
                            "وحدات الاتحاد كلها مع مطالباته.");
                    RequireMoney(line.Amount,
                        $"نصيب الوحدة «{unit.UnitCode}» من " +
                        $"المطالبة «{title}»", allowZero: true);
                    if (line.Payments == null)
                        throw Fail(
                            $"سدادات نصيب الوحدة «{unit.UnitCode}» " +
                            $"من المطالبة «{title}» غير محمّلة — " +
                            "حمّلها قبل التحويل.");
                    linesTotal += line.Amount;

                    string claimId = $"C{charge.Id}-L{line.Id}";
                    decimal allocated = 0m;
                    foreach (var payment in line.Payments)
                    {
                        if (payment == null)
                            throw Fail(
                                $"نصيب الوحدة «{unit.UnitCode}» " +
                                "فيه سداد غائب.");
                        if (payment.Id <= 0)
                            throw Fail(
                                "المحوّل لسدادات محفوظة بمعرّفات " +
                                "فعلية، لا لسداد لم يُحفظ بعد.");
                        if (!seenPaymentIds.Add(payment.Id))
                            throw Fail(
                                $"سداد مكرر المعرّف: {payment.Id}.");
                        if (payment.ChargeLineId != 0
                            && payment.ChargeLineId != line.Id)
                            throw Fail(
                                $"السداد {payment.Id} مربوط بسطر " +
                                "آخر غير الذي ورد تحته — صحّح التحميل.");
                        if (cancelled && !payment.IsReversed)
                            throw Fail(
                                $"المطالبة «{title}» ملغاة وعليها " +
                                "سداد مسجل — وضع لا تسمح به خدمة " +
                                "الاتحاد، ويُصحَّح في البيانات " +
                                "القائمة قبل العرض لا يُخفى هنا.");
                        RequireMoney(payment.Amount,
                            $"سداد الوحدة «{unit.UnitCode}» على " +
                            $"المطالبة «{title}»", allowZero: false);
                        if (payment.PaidAt == default)
                            throw Fail(
                                $"سداد الوحدة «{unit.UnitCode}» " +
                                "بلا تاريخ — صحّح البيانات قبل العرض.");
                        // المعكوس يبقى ظاهرًا بحالته ولا يدخل
                        // مخصص السطر ولا متبقيه.
                        allocated += payment.EffectiveAmount;
                        receipts.Add(new OwnersReceiptSnapshot(
                            $"PAY-{payment.Id}", payment.Id,
                            unit.UnitKey, payment.Amount,
                            payment.PaidAt.Date, Clean(payment.Method),
                            Clean(payment.Reference),
                            OwnersFundKind.Operating, 0m, 0m,
                            ReadOnly(new[]
                            {
                                new OwnersReceiptAllocation(
                                    claimId, claimTitle,
                                    OwnersFundKind.Operating,
                                    payment.Amount,
                                    OwnersAllocationSource.ReceiptCash,
                                    payment.PaidAt.Date,
                                    payment.IsReversed)
                            }),
                            payment.IsReversed
                                ? OwnersReceiptStatus.Reversed
                                : OwnersReceiptStatus.Posted,
                            payment.IsReversed
                                ? $"PAY-{payment.Id}-REV" : null,
                            payment.ReversedAtUtc?.Date,
                            Clean(payment.ReversalReason),
                            null));
                    }
                    if (allocated > line.Amount)
                        throw Fail(
                            $"سدادات الوحدة «{unit.UnitCode}» على " +
                            $"المطالبة «{title}» ({allocated:0.00}) " +
                            $"أكبر من نصيبها ({line.Amount:0.00}) — " +
                            "فائض لا يبتلعه المحوّل صامتًا، " +
                            "يُصحَّح في البيانات القائمة أولًا.");

                    decimal remaining = line.Amount - allocated;
                    var status = cancelled
                        ? OwnersClaimStatus.Cancelled
                        : remaining <= 0m
                            ? OwnersClaimStatus.Paid
                            : allocated > 0m
                                ? OwnersClaimStatus.PartiallyPaid
                                : OwnersClaimStatus.Open;
                    claims.Add(new OwnersClaimSnapshot(
                        claimId, unit.UnitKey, unit.Label,
                        OwnersFundKind.Operating, claimTitle,
                        line.Amount, allocated, remaining,
                        charge.DueDate.Date,
                        charge.IssuedAtUtc.Date, status,
                        cancelled ? Clean(charge.CancelReason) : null));
                }
                if (linesTotal != charge.TotalAmount)
                    throw Fail(
                        $"مجموع أسطر المطالبة «{title}» " +
                        $"({linesTotal:0.00}) لا يساوي إجماليها " +
                        $"({charge.TotalAmount:0.00}) — حمّل " +
                        "أسطرها كلها أو صحّح البيانات قبل العرض.");
            }
        }

        // ---------- المصروفات وخطط الرسوم ----------
        private static void ConvertExpenses(
            int associationId,
            IReadOnlyList<OwnersExpense> expenses,
            List<OwnersFundExpenseSnapshot> recorded,
            List<OwnersOperationalCancelledExpenseRow> cancelled)
        {
            var seenIds = new HashSet<int>();
            foreach (var expense in expenses)
            {
                if (expense == null)
                    throw Fail("قائمة المصروفات فيها مصروف غائب.");
                if (expense.Id <= 0)
                    throw Fail(
                        "المحوّل لمصروفات محفوظة بمعرّفات فعلية، " +
                        "لا لمصروف لم يُحفظ بعد.");
                if (expense.AssociationId != associationId)
                    throw Fail(
                        $"المصروف «{expense.Title}» يخص اتحادًا " +
                        "آخر — لا تُخلط بيانات اتحادين في لقطة واحدة.");
                if (!seenIds.Add(expense.Id))
                    throw Fail(
                        $"مصروف مكرر المعرّف في البيانات: {expense.Id}.");
                string category = RequireText(
                    expense.Category, "بند المصروف");
                string title = RequireText(
                    expense.Title, "عنوان المصروف");
                RequireMoney(expense.Amount,
                    $"مبلغ المصروف «{title}»", allowZero: false);
                if (expense.ExpenseDate == default)
                    throw Fail(
                        $"المصروف «{title}» بلا تاريخ صرف — " +
                        "صحّح البيانات قبل العرض.");
                switch (expense.Status)
                {
                    case OwnersUnionConstants.ExpenseRecorded:
                        recorded.Add(new OwnersFundExpenseSnapshot(
                            expense.Id, OwnersFundKind.Operating,
                            expense.Amount, expense.ExpenseDate.Date,
                            $"{category} — {title}",
                            Clean(expense.Reference)));
                        break;
                    case OwnersUnionConstants.ExpenseCancelled:
                        cancelled.Add(
                            new OwnersOperationalCancelledExpenseRow(
                                expense.Id, category, title,
                                expense.Amount,
                                expense.ExpenseDate.Date,
                                Clean(expense.Method),
                                Clean(expense.Reference),
                                Clean(expense.CancelReason),
                                expense.CancelledAtUtc));
                        break;
                    default:
                        throw Fail(
                            $"حالة المصروف «{title}» غير معروفة: " +
                            $"{expense.Status}.");
                }
            }
        }

        private static List<OwnersOperationalFeePlanRow>
            ConvertFeePlans(
                int associationId,
                IReadOnlyList<OwnersFeePlan> feePlans, DateTime day)
        {
            var seenIds = new HashSet<int>();
            var rows = new List<OwnersOperationalFeePlanRow>();
            foreach (var plan in feePlans)
            {
                if (plan == null)
                    throw Fail("قائمة خطط الرسوم فيها خطة غائبة.");
                if (plan.Id <= 0)
                    throw Fail(
                        "المحوّل لخطط رسوم محفوظة بمعرّفات فعلية، " +
                        "لا لخطة لم تُحفظ بعد.");
                if (plan.AssociationId != associationId)
                    throw Fail(
                        $"خطة الرسوم «{plan.Title}» تخص اتحادًا " +
                        "آخر — لا تُخلط بيانات اتحادين في لقطة واحدة.");
                if (!seenIds.Add(plan.Id))
                    throw Fail(
                        $"خطة رسوم مكررة المعرّف: {plan.Id}.");
                string title = RequireText(
                    plan.Title, "عنوان خطة الرسوم");
                RequireMoney(plan.AmountPerPeriod,
                    $"مبلغ فترة خطة الرسوم «{title}»",
                    allowZero: false);
                if (!OwnersUnionConstants.Frequencies
                        .Contains(plan.Frequency))
                    throw Fail(
                        $"دورية خطة الرسوم «{title}» غير معروفة: " +
                        $"{plan.Frequency}.");
                if (plan.FirstDueDate == default
                    || plan.GeneratedCount < 0)
                    throw Fail(
                        $"خطة الرسوم «{title}» بلا أول استحقاق " +
                        "أو بعدد فترات سالب — صحّح البيانات.");
                rows.Add(new OwnersOperationalFeePlanRow(
                    plan.Id, title, plan.AmountPerPeriod,
                    plan.Basis, plan.Frequency,
                    plan.FirstDueDate.Date,
                    OwnersUnionLogic.NextDueDate(plan),
                    plan.GeneratedCount,
                    plan.IsActive
                        ? OwnersUnionLogic
                            .DueOccurrences(plan, day).Count
                        : 0,
                    plan.IsActive, Clean(plan.Notes)));
            }
            return rows
                .OrderByDescending(r => r.IsActive)
                .ThenBy(r => r.Title, StringComparer.Ordinal)
                .ThenBy(r => r.FeePlanId)
                .ToList();
        }

        // ---------- الصناديق ومواقف الوحدات ----------
        private static List<OwnersFundBalance> FundBalances(
            OwnersAssociationSummary summary) => new()
            {
                new(OwnersFundKind.Operating, 0m,
                    summary.TotalCollected, 0m, 0m, 0m,
                    summary.TotalExpenses, 0m, summary.FundBalance),
                new(OwnersFundKind.Reserve, 0m, 0m, 0m, 0m, 0m,
                    0m, 0m, 0m),
                new(OwnersFundKind.Deposit, 0m, 0m, 0m, 0m, 0m,
                    0m, 0m, 0m)
            };

        private static List<OwnersUnitPosition> UnitPositions(
            IReadOnlyList<OwnersOperationalUnitRow> units,
            IReadOnlyList<OwnersClaimSnapshot> claims, DateTime day)
        {
            var positions = new List<OwnersUnitPosition>();
            foreach (var unit in units)
            {
                var own = claims
                    .Where(c => c.UnitId == unit.UnitKey
                        && c.Status != OwnersClaimStatus.Cancelled)
                    .ToList();
                decimal charged = own.Sum(c => c.Amount);
                decimal allocated = own.Sum(c => c.Allocated);
                decimal overdue = own
                    .Where(c => c.DueDate < day)
                    .Sum(c => c.Remaining);
                var funds = new List<OwnersUnitFundPosition>
                {
                    new(OwnersFundKind.Operating, charged, allocated,
                        charged - allocated, overdue, 0m),
                    new(OwnersFundKind.Reserve, 0m, 0m, 0m, 0m, 0m),
                    new(OwnersFundKind.Deposit, 0m, 0m, 0m, 0m, 0m)
                };
                positions.Add(new OwnersUnitPosition(
                    unit.UnitKey, day, ReadOnly(funds),
                    charged, allocated, charged - allocated,
                    overdue, 0m));
            }
            return positions;
        }

        private static List<string> Notes() => new()
        {
            "لقطة قراءة فقط من بيانات الاتحاد القائمة: أي " +
            "تسجيل جديد يكون من شاشة الاتحاد القائمة وخدمتها، " +
            "لا من قسم خطة 4.",
            "كل المبالغ في صندوق التشغيل لأن البيانات القائمة " +
            "لا تصنّف احتياطيًا أو وديعة؛ صفرهما يعني «غير " +
            "مصنّف» لا أنهما فارغان فعلًا، ولا رصيد افتتاحي مخترع.",
            "أرقام PAY-… معرّفات سداد مصدرية لا أرقام إيصالات " +
            "مرقّمة، ولا دفع مقدم في النظام القائم؛ وكل سداد " +
            "باقٍ مخصصًا لسطر مطالبته نفسه.",
            "لا اجتماعات ولا قرارات ولا صيانة وقائية ولا أوامر " +
            "شغل في البيانات القائمة، فتبقى فارغة ولا تُخترع؛ " +
            "وخطط الرسوم ليست خطط صيانة.",
            "وزن عضو الحوكمة مساحة×معامل من بيانات وحدته، " +
            "وأهلية التصويت غير مسجلة قائمًا فالكل مؤهل " +
            "افتراضيًا — لا يُبنى نصاب على ذلك قبل قرار لائحة الاتحاد."
        };

        // ---------- أدوات تحقق صغيرة ----------
        private static string UnitKey(int unitId) => $"U-{unitId}";

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string RequireText(string? value, string label) =>
            Clean(value) ?? throw Fail($"{label} مطلوب للتحويل.");

        private static void RequireMoney(
            decimal value, string label, bool allowZero)
        {
            if (value < 0m || (!allowZero && value == 0m))
                throw Fail(allowZero
                    ? $"{label} لا يكون سالبًا."
                    : $"{label} يجب أن يكون أكبر من صفر.");
            if (decimal.Round(value, 2) != value)
                throw Fail(
                    $"{label} بأكثر من قرشين ({value}) — " +
                    "لا يُقرَّب صامتًا في التحويل.");
        }

        private static IReadOnlyList<T> ReadOnly<T>(List<T> items) =>
            items.AsReadOnly();

        private static IReadOnlyList<T> ReadOnly<T>(T[] items) =>
            new ReadOnlyCollection<T>(items);

        private static OwnersUnionFundException Fail(string message) =>
            new(message);
    }
}
