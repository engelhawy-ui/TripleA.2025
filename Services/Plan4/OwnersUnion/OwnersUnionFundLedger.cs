
namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// دفتر صناديق اتحاد ملاك واحد في الذاكرة: مطالبات لكل
    /// وحدة داخل صندوق (تشغيل/احتياطي/وديعة)، إيصالات تحصيل
    /// مرقّمة توزَّع على أقدم مطالبة مستحقة أولًا والباقي دفع
    /// مقدم، عكس إيصال، مصروفات وتحويلات وردود، وأرصدة
    /// صناديق ومواقف وحدات وأعمار متأخرات — كلها decimal
    /// بقرشين تمامًا، وكل مبلغ يتحرك مرة واحدة في مكانه.
    ///
    /// قواعد ثابتة لا تتغير بالشاشة:
    /// - ترقيم الإيصالات متسلسل لكل سنة ولا يُعاد رقم أبدًا،
    ///   ولا يحترق رقم عند فشل تحقق قبل الإصدار.
    /// - التوزيع أقدم استحقاقًا ثم أقدم إصدارًا ثم معرّف
    ///   المطالبة، عبر صناديق الوحدة كلها بترتيب الاستحقاق؛
    ///   نقد كل تخصيص يدخل صندوق مطالبته.
    /// - الدفع المقدم محفوظ لوحدته وصندوقه: يطبَّق تلقائيًا
    ///   على مطالبة لاحقة من نفس الوحدة والصندوق (الأقدم
    ///   أولًا)، ولا يعبر وحدة أو صندوقًا، ويخرج ردًّا صريحًا.
    /// - عكس الإيصال يعيد فتح مطالباته ويبطل دفعه المقدم
    ///   وتطبيقاته، ويرفض إن كان الدفع المقدم رُدّ لصاحبه أو
    ///   كان العكس سيُسلب صندوقًا مقيّدًا صُرف منه.
    /// - الاحتياطي والوديعة لا يسلِبان أبدًا؛ الوديعة لا
    ///   تُحوَّل لصندوق آخر؛ التحويل والرد والعكس بأسباب
    ///   مكتوبة؛ التشغيل وحده قد يظهر سالبًا كما هو.
    /// كل عملية مقفلة بقفل واحد فلا تتداخل عمليتان في نفس
    /// النسخة؛ الحفظ المتزامن عبر الأجهزة مسؤولية طبقة
    /// الحفظ (قيد فريد على رقم الإيصال داخل معاملة).
    /// </summary>
    public sealed class OwnersUnionFundLedger
    {
        private readonly object _gate = new();
        private readonly string _receiptPrefix;
        private readonly Dictionary<int, int> _nextReceiptByYear = new();
        private readonly Dictionary<int, int> _nextReversalByYear = new();
        private readonly int _firstReceiptSequence;
        private readonly Dictionary<OwnersFundKind, FundState> _funds = new();
        private readonly Dictionary<string, ClaimState> _claims =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, ReceiptState> _receipts =
            new(StringComparer.Ordinal);
        private readonly Dictionary<string, ReceiptState> _byIdempotencyKey =
            new(StringComparer.Ordinal);
        private readonly List<AllocationState> _allocations = new();
        private readonly List<OwnersFundExpenseSnapshot> _expenses = new();
        private readonly List<OwnersFundTransferSnapshot> _transfers = new();
        private readonly List<OwnersAdvanceRefundSnapshot> _refunds = new();
        private long _nextMovementId = 1;

        /// <param name="associationKey">معرّف الاتحاد (للعرض/الربط).</param>
        /// <param name="receiptPrefix">بادئة رقم الإيصال، مثل OU.</param>
        /// <param name="firstReceiptSequence">
        /// أول رقم في أول سنة تصدر فيها إيصالات (ترحيل دفتر ورقي).
        /// السنوات التالية تبدأ من 1.
        /// </param>
        /// <param name="openingBalances">
        /// أرصدة افتتاحية صريحة لكل صندوق؛ غياب صندوق يعني صفرًا
        /// لا مبلغًا مخترعًا. الافتتاحي السالب للتشغيل فقط.
        /// </param>
        public OwnersUnionFundLedger(
            string associationKey,
            string receiptPrefix = "OU",
            int firstReceiptSequence = 1,
            IReadOnlyDictionary<OwnersFundKind, decimal>? openingBalances
                = null)
        {
            AssociationKey = RequireText(associationKey, "معرّف الاتحاد");
            _receiptPrefix = ValidatePrefix(receiptPrefix);
            if (firstReceiptSequence < 1)
                throw new OwnersUnionFundException(
                    "أول رقم إيصال يجب أن يكون 1 على الأقل.");
            _firstReceiptSequence = firstReceiptSequence;

            foreach (var kind in AllFunds)
            {
                decimal opening = 0m;
                if (openingBalances != null
                    && openingBalances.TryGetValue(kind, out var value))
                    opening = value;
                RequireMoney(opening, "الرصيد الافتتاحي", allowZero: true,
                    allowNegative: kind == OwnersFundKind.Operating);
                if (kind.IsRestricted() && opening < 0m)
                    throw new OwnersUnionFundException(
                        $"{kind.ArabicName()} صندوق مقيّد لا يفتح برصيد سالب.");
                _funds[kind] = new FundState(kind, opening);
            }
            if (openingBalances != null)
                foreach (var kind in openingBalances.Keys)
                    if (!_funds.ContainsKey(kind))
                        throw new OwnersUnionFundException(
                            $"صندوق افتتاحي غير معروف: {(int)kind}.");
        }

        public string AssociationKey { get; }

        private static readonly OwnersFundKind[] AllFunds =
        {
            OwnersFundKind.Operating,
            OwnersFundKind.Reserve,
            OwnersFundKind.Deposit
        };

        // ---------- مطالبات ----------
        /// <summary>
        /// تسجيل مطالبة على وحدة داخل صندوق، وتطبيق أي دفع
        /// مقدم محفوظ لنفس الوحدة والصندوق عليها فورًا
        /// (الأقدم أولًا). مطالبة مكررة المعرّف مرفوضة.
        /// </summary>
        public OwnersClaimSnapshot AddClaim(
            string claimId, string unitId, OwnersFundKind fundKind,
            string title, decimal amount, DateTime dueDate,
            DateTime issuedDate, string? unitLabel = null)
        {
            lock (_gate)
            {
                claimId = RequireText(claimId, "معرّف المطالبة");
                unitId = RequireText(unitId, "معرّف الوحدة");
                title = RequireText(title, "عنوان المطالبة");
                RequireFund(fundKind);
                RequireMoney(amount, "مبلغ المطالبة");
                RequireDate(dueDate, "تاريخ استحقاق المطالبة");
                RequireDate(issuedDate, "تاريخ إصدار المطالبة");
                if (_claims.ContainsKey(claimId))
                    throw new OwnersUnionFundException(
                        $"مطالبة بنفس المعرّف موجودة أصلًا: {claimId}.");

                var claim = new ClaimState(claimId, unitId,
                    Clean(unitLabel), fundKind, title, amount,
                    dueDate.Date, issuedDate.Date);
                _claims.Add(claimId, claim);
                ApplyAdvancesTo(claim);
                return Snapshot(claim);
            }
        }

        /// <summary>
        /// إلغاء مطالبة بسبب مكتوب. مطالبة عليها أي تخصيص
        /// قائم لا تُلغى — اعكس الإيصال أولًا فيظهر أثره.
        /// </summary>
        public OwnersClaimSnapshot CancelClaim(
            string claimId, string reason)
        {
            lock (_gate)
            {
                var claim = RequireClaim(claimId);
                reason = RequireText(reason, "سبب إلغاء المطالبة");
                if (claim.IsCancelled)
                    throw new OwnersUnionFundException(
                        $"المطالبة {claim.ClaimId} ملغاة أصلًا.");
                if (AllocatedFor(claim.ClaimId) > 0m)
                    throw new OwnersUnionFundException(
                        $"المطالبة {claim.ClaimId} عليها سداد قائم " +
                        "فلا تُلغى — اعكس إيصال السداد أولًا.");
                claim.IsCancelled = true;
                claim.CancelReason = reason;
                return Snapshot(claim);
            }
        }

        public OwnersClaimSnapshot Claim(string claimId)
        {
            lock (_gate) return Snapshot(RequireClaim(claimId));
        }

        /// <summary>مطالبات وحدة (أو الكل) مرتبة بالاستحقاق.</summary>
        public IReadOnlyList<OwnersClaimSnapshot> Claims(
            string? unitId = null, bool includeCancelled = true)
        {
            lock (_gate)
            {
                return _claims.Values
                    .Where(c => unitId == null || c.UnitId == unitId.Trim())
                    .Where(c => includeCancelled || !c.IsCancelled)
                    .OrderBy(c => c.DueDate).ThenBy(c => c.IssuedDate)
                    .ThenBy(c => c.ClaimId, StringComparer.Ordinal)
                    .Select(Snapshot).ToList();
            }
        }

        // ---------- إيصالات: إصدار وتوزيع أقدم مطالبة ----------
        /// <summary>
        /// إصدار إيصال تحصيل مرقّم لوحدة: يوزَّع على مطالباتها
        /// المفتوحة أقدم استحقاقًا أولًا (عبر الصناديق، ونقد
        /// كل جزء لصندوق مطالبته)، والباقي دفع مقدم في
        /// <paramref name="advanceFundKind"/> (التشغيل افتراضًا،
        /// ويُمرَّر صراحة إن كان الباقي وديعة أو احتياطيًا).
        /// مفتاح عدم تكرار اختياري: إعادة نفس الطلب بنفس
        /// المفتاح والبيانات تعيد الإيصال نفسه بلا رقم جديد،
        /// ونفس المفتاح ببيانات مختلفة خطأ صريح.
        /// </summary>
        public OwnersReceiptSnapshot IssueReceipt(
            string unitId, decimal amount, DateTime date,
            OwnersFundKind advanceFundKind = OwnersFundKind.Operating,
            string? method = null, string? reference = null,
            string? idempotencyKey = null)
        {
            lock (_gate)
            {
                unitId = RequireText(unitId, "معرّف الوحدة");
                RequireMoney(amount, "مبلغ الإيصال");
                RequireDate(date, "تاريخ الإيصال");
                RequireFund(advanceFundKind);
                idempotencyKey = Clean(idempotencyKey);

                if (idempotencyKey != null
                    && _byIdempotencyKey.TryGetValue(
                        idempotencyKey, out var prior))
                {
                    if (prior.UnitId != unitId
                        || prior.Amount != amount
                        || prior.Date != date.Date
                        || prior.AdvanceFundKind != advanceFundKind)
                        throw new OwnersUnionFundException(
                            "مفتاح عدم التكرار مستخدم أصلًا لإيصال " +
                            $"ببيانات مختلفة ({prior.Number}) — " +
                            "راجع الطلب قبل إعادة الإرسال.");
                    return Snapshot(prior);
                }

                // خطة التوزيع كاملة قبل حجز أي رقم: فشل تحقق
                // لا يحرق رقم إيصال.
                var open = _claims.Values
                    .Where(c => c.UnitId == unitId && !c.IsCancelled)
                    .Select(c => (Claim: c,
                        Remaining: c.Amount - AllocatedFor(c.ClaimId)))
                    .Where(x => x.Remaining > 0m)
                    .OrderBy(x => x.Claim.DueDate)
                    .ThenBy(x => x.Claim.IssuedDate)
                    .ThenBy(x => x.Claim.ClaimId, StringComparer.Ordinal)
                    .ToList();

                decimal left = amount;
                var plan = new List<(ClaimState Claim, decimal Amount)>();
                foreach (var (claim, remaining) in open)
                {
                    if (left <= 0m) break;
                    decimal take = Math.Min(left, remaining);
                    plan.Add((claim, take));
                    left -= take;
                }
                decimal advanceAmount = left;

                int sequence = NextSequence(
                    _nextReceiptByYear, date.Year, _firstReceiptSequence);
                string number =
                    $"{_receiptPrefix}-{date.Year}-{sequence:D6}";
                var receipt = new ReceiptState(number, sequence, unitId,
                    amount, date.Date, Clean(method), Clean(reference),
                    advanceFundKind, advanceAmount, idempotencyKey);
                _receipts.Add(number, receipt);
                if (idempotencyKey != null)
                    _byIdempotencyKey.Add(idempotencyKey, receipt);

                foreach (var (claim, take) in plan)
                {
                    _allocations.Add(new AllocationState(number,
                        claim.ClaimId, take,
                        OwnersAllocationSource.ReceiptCash, date.Date));
                    _funds[claim.FundKind].ReceiptsIn += take;
                }
                if (advanceAmount > 0m)
                    _funds[advanceFundKind].ReceiptsIn += advanceAmount;
                return Snapshot(receipt);
            }
        }

        public OwnersReceiptSnapshot Receipt(string number)
        {
            lock (_gate) return Snapshot(RequireReceipt(number));
        }

        /// <summary>كل الإيصالات مرتبة بالتاريخ ثم الرقم.</summary>
        public IReadOnlyList<OwnersReceiptSnapshot> Receipts(
            string? unitId = null)
        {
            lock (_gate)
            {
                return _receipts.Values
                    .Where(r => unitId == null || r.UnitId == unitId.Trim())
                    .OrderBy(r => r.Date)
                    .ThenBy(r => r.Number, StringComparer.Ordinal)
                    .Select(Snapshot).ToList();
            }
        }

        // ---------- عكس إيصال ----------
        /// <summary>
        /// عكس إيصال كاملًا برقم عكس مستقل وسبب مكتوب: يعيد
        /// فتح مطالباته، ويبطل دفعه المقدم وتطبيقاته على
        /// مطالبات لاحقة، ويخرج نقده من صناديقه. مرفوض إن كان
        /// معكوسًا أصلًا، أو رُدّ دفعه المقدم لصاحبه، أو كان
        /// سيُسلب صندوقًا مقيّدًا (نقده صُرف منه فعلًا).
        /// الرقم الأصلي لا يُعاد استخدامه أبدًا.
        /// </summary>
        public OwnersReceiptReversalSnapshot ReverseReceipt(
            string number, DateTime reversalDate, string reason)
        {
            lock (_gate)
            {
                var receipt = RequireReceipt(number);
                reason = RequireText(reason, "سبب عكس الإيصال");
                RequireDate(reversalDate, "تاريخ عكس الإيصال");
                if (receipt.Status == OwnersReceiptStatus.Reversed)
                    throw new OwnersUnionFundException(
                        $"الإيصال {receipt.Number} معكوس أصلًا " +
                        $"برقم {receipt.ReversalNumber}.");
                if (reversalDate.Date < receipt.Date)
                    throw new OwnersUnionFundException(
                        "تاريخ عكس الإيصال قبل تاريخ الإيصال نفسه — " +
                        "صحّح التاريخ.");
                if (receipt.AdvanceRefunded > 0m)
                    throw new OwnersUnionFundException(
                        $"من الدفع المقدم للإيصال {receipt.Number} " +
                        "رُدّ مبلغ لصاحبه فعلًا فلا يُعكس — " +
                        "عالج الرد أولًا بسجل مستقل.");

                var sourced = _allocations
                    .Where(a => a.ReceiptNumber == receipt.Number
                                && !a.IsReversed).ToList();
                var latest = sourced.Count == 0
                    ? receipt.Date
                    : sourced.Max(a => a.AllocationDate);
                if (reversalDate.Date < latest)
                    throw new OwnersUnionFundException(
                        "تاريخ العكس قبل تاريخ تطبيق دفع مقدم من " +
                        "هذا الإيصال على مطالبة لاحقة — صحّح التاريخ.");

                // أثر النقد لكل صندوق: تخصيصات نقد الإيصال
                // المباشرة لصناديق مطالباتها + الدفع المقدم كله
                // لصندوقه (تطبيقاته داخله لا مبلغ إضافي).
                var impact = new Dictionary<OwnersFundKind, decimal>();
                foreach (var allocation in sourced.Where(a =>
                             a.Source
                                 == OwnersAllocationSource.ReceiptCash))
                {
                    var kind = _claims[allocation.ClaimId].FundKind;
                    impact[kind] = impact.GetValueOrDefault(kind)
                        + allocation.Amount;
                }
                if (receipt.AdvanceOriginal > 0m)
                    impact[receipt.AdvanceFundKind] =
                        impact.GetValueOrDefault(receipt.AdvanceFundKind)
                        + receipt.AdvanceOriginal;
                foreach (var (kind, sum) in impact)
                    if (kind.IsRestricted()
                        && _funds[kind].Balance - sum < 0m)
                        throw new OwnersUnionFundException(
                            $"عكس الإيصال {receipt.Number} سيُسلب " +
                            $"{kind.ArabicName()} لأن نقده صُرف منه " +
                            "فعلًا — لا يُعكس قبل معالجة الصرف.");

                foreach (var allocation in sourced)
                    allocation.IsReversed = true;
                foreach (var (kind, sum) in impact)
                    _funds[kind].ReversalsOut += sum;
                receipt.AdvanceApplied = 0m;
                receipt.Status = OwnersReceiptStatus.Reversed;
                int sequence = NextSequence(
                    _nextReversalByYear, reversalDate.Year, 1);
                receipt.ReversalNumber =
                    $"{_receiptPrefix}-REV-{reversalDate.Year}-{sequence:D6}";
                receipt.ReversalDate = reversalDate.Date;
                receipt.ReversalReason = reason;
                return new OwnersReceiptReversalSnapshot(
                    receipt.ReversalNumber, receipt.Number,
                    receipt.Amount, reversalDate.Date, reason);
            }
        }

        // ---------- دفع مقدم: رد لصاحبه ----------
        /// <summary>دفعات مقدمة محفوظة (لوحدة أو الكل).</summary>
        public IReadOnlyList<OwnersAdvanceSnapshot> Advances(
            string? unitId = null, bool includeReversed = false)
        {
            lock (_gate)
            {
                return _receipts.Values
                    .Where(r => r.AdvanceOriginal > 0m)
                    .Where(r => unitId == null || r.UnitId == unitId.Trim())
                    .Where(r => includeReversed
                        || r.Status != OwnersReceiptStatus.Reversed)
                    .OrderBy(r => r.Date)
                    .ThenBy(r => r.Number, StringComparer.Ordinal)
                    .Select(AdvanceSnapshot).ToList();
            }
        }

        /// <summary>
        /// رد دفع مقدم (أو وديعة) لصاحبه من صندوقه، أقدم
        /// إيصال أولًا، بسبب مكتوب. لا يتجاوز المحفوظ للوحدة
        /// في الصندوق ولا رصيد الصندوق نفسه.
        /// </summary>
        public OwnersAdvanceRefundSnapshot RefundAdvance(
            string unitId, OwnersFundKind fundKind, decimal amount,
            DateTime date, string reason)
        {
            lock (_gate)
            {
                unitId = RequireText(unitId, "معرّف الوحدة");
                RequireFund(fundKind);
                RequireMoney(amount, "مبلغ رد الدفع المقدم");
                RequireDate(date, "تاريخ رد الدفع المقدم");
                reason = RequireText(reason, "سبب رد الدفع المقدم");

                var sources = _receipts.Values
                    .Where(r => r.UnitId == unitId
                        && r.AdvanceFundKind == fundKind
                        && r.Status != OwnersReceiptStatus.Reversed
                        && r.AdvanceRemaining > 0m)
                    .OrderBy(r => r.Date)
                    .ThenBy(r => r.Number, StringComparer.Ordinal)
                    .ToList();
                decimal held = sources.Sum(r => r.AdvanceRemaining);
                if (amount > held)
                    throw new OwnersUnionFundException(
                        $"المحفوظ للوحدة في {fundKind.ArabicName()} " +
                        $"هو {held:0.00} فقط فلا يُردّ {amount:0.00}.");
                if (amount > _funds[fundKind].Balance)
                    throw new OwnersUnionFundException(
                        $"رصيد {fundKind.ArabicName()} الحالي " +
                        $"{_funds[fundKind].Balance:0.00} لا يكفي " +
                        "لرد هذا المبلغ — نقد الصندوق صُرف منه.");

                decimal left = amount;
                var used = new List<string>();
                foreach (var source in sources)
                {
                    if (left <= 0m) break;
                    decimal take = Math.Min(left, source.AdvanceRemaining);
                    source.AdvanceRefunded += take;
                    used.Add(source.Number);
                    left -= take;
                }
                _funds[fundKind].AdvanceRefundsOut += amount;
                var refund = new OwnersAdvanceRefundSnapshot(
                    _nextMovementId++, unitId, fundKind, amount,
                    date.Date, reason, used);
                _refunds.Add(refund);
                return refund;
            }
        }

        // ---------- مصروفات وتحويلات الصناديق ----------
        /// <summary>
        /// مصروف من صندوق بعينه. الاحتياطي والوديعة لا يُصرف
        /// منهما فوق الرصيد؛ التشغيل قد يسلب ويظهر كما هو.
        /// صرف الوديعة مصروفًا لا يكون إلا لصاحبها ردًّا —
        /// لذلك مصروف الوديعة مرفوض هنا صراحة.
        /// </summary>
        public OwnersFundExpenseSnapshot RecordExpense(
            OwnersFundKind fundKind, decimal amount, DateTime date,
            string title, string? reference = null)
        {
            lock (_gate)
            {
                RequireFund(fundKind);
                RequireMoney(amount, "مبلغ مصروف الصندوق");
                RequireDate(date, "تاريخ مصروف الصندوق");
                title = RequireText(title, "عنوان مصروف الصندوق");
                if (fundKind == OwnersFundKind.Deposit)
                    throw new OwnersUnionFundException(
                        "الوديعة أمانة لا تُصرف مصروفًا — تخرج " +
                        "ردًّا لصاحبها فقط من «رد دفع مقدم».");
                if (fundKind.IsRestricted()
                    && amount > _funds[fundKind].Balance)
                    throw new OwnersUnionFundException(
                        $"رصيد {fundKind.ArabicName()} " +
                        $"{_funds[fundKind].Balance:0.00} لا يكفي " +
                        $"لمصروف {amount:0.00}.");

                _funds[fundKind].ExpensesOut += amount;
                var expense = new OwnersFundExpenseSnapshot(
                    _nextMovementId++, fundKind, amount, date.Date,
                    title, Clean(reference));
                _expenses.Add(expense);
                return expense;
            }
        }

        /// <summary>
        /// تحويل بين صندوقين بسبب مكتوب (قرار مجلس مثلًا):
        /// من التشغيل للاحتياطي أو العكس عند عجز تشغيل.
        /// الوديعة لا تخرج تحويلًا أبدًا، والمصدر يجب أن
        /// يكفي رصيده — لا احتياطي وهمي من تشغيل سالب.
        /// </summary>
        public OwnersFundTransferSnapshot Transfer(
            OwnersFundKind fromFund, OwnersFundKind toFund,
            decimal amount, DateTime date, string reason)
        {
            lock (_gate)
            {
                RequireFund(fromFund);
                RequireFund(toFund);
                RequireMoney(amount, "مبلغ التحويل بين الصناديق");
                RequireDate(date, "تاريخ التحويل بين الصناديق");
                reason = RequireText(reason, "سبب التحويل بين الصناديق");
                if (fromFund == toFund)
                    throw new OwnersUnionFundException(
                        "التحويل من صندوق لنفسه لا معنى له — " +
                        "اختر صندوقين مختلفين.");
                if (fromFund == OwnersFundKind.Deposit)
                    throw new OwnersUnionFundException(
                        "الوديعة أمانة لا تُحوَّل لصندوق آخر — " +
                        "تخرج ردًّا لصاحبها فقط.");
                if (amount > _funds[fromFund].Balance)
                    throw new OwnersUnionFundException(
                        $"رصيد {fromFund.ArabicName()} " +
                        $"{_funds[fromFund].Balance:0.00} لا يكفي " +
                        $"لتحويل {amount:0.00}.");

                _funds[fromFund].TransfersOut += amount;
                _funds[toFund].TransfersIn += amount;
                var transfer = new OwnersFundTransferSnapshot(
                    _nextMovementId++, fromFund, toFund, amount,
                    date.Date, reason);
                _transfers.Add(transfer);
                return transfer;
            }
        }

        public IReadOnlyList<OwnersFundExpenseSnapshot> Expenses()
        {
            lock (_gate) return _expenses.ToList();
        }

        public IReadOnlyList<OwnersFundTransferSnapshot> Transfers()
        {
            lock (_gate) return _transfers.ToList();
        }

        public IReadOnlyList<OwnersAdvanceRefundSnapshot> AdvanceRefunds()
        {
            lock (_gate) return _refunds.ToList();
        }

        // ---------- أرصدة ومواقف وأعمار ----------
        /// <summary>أرصدة الصناديق الثلاثة بمكوناتها.</summary>
        public IReadOnlyList<OwnersFundBalance> FundBalances()
        {
            lock (_gate)
                return AllFunds.Select(kind =>
                {
                    var f = _funds[kind];
                    return new OwnersFundBalance(kind, f.Opening,
                        f.ReceiptsIn, f.ReversalsOut, f.TransfersIn,
                        f.TransfersOut, f.ExpensesOut,
                        f.AdvanceRefundsOut, f.Balance);
                }).ToList();
        }

        public OwnersFundBalance FundBalance(OwnersFundKind kind)
        {
            lock (_gate)
            {
                RequireFund(kind);
                return FundBalances().Single(b => b.FundKind == kind);
            }
        }

        /// <summary>
        /// موقف وحدة في تاريخ: لكل صندوق مطالبها ومسددها
        /// ومتبقيها ومتأخرها (استحقاق قبل التاريخ) ودفعها
        /// المقدم المحفوظ — بلا صافي يخلط الوديعة بالتشغيل.
        /// </summary>
        public OwnersUnitPosition UnitPosition(
            string unitId, DateTime asOf)
        {
            lock (_gate)
            {
                unitId = RequireText(unitId, "معرّف الوحدة");
                RequireDate(asOf, "تاريخ موقف الوحدة");
                var rows = new List<OwnersUnitFundPosition>();
                foreach (var kind in AllFunds)
                {
                    var claims = _claims.Values
                        .Where(c => c.UnitId == unitId
                            && c.FundKind == kind && !c.IsCancelled)
                        .ToList();
                    decimal charged = claims.Sum(c => c.Amount);
                    decimal allocated = claims.Sum(
                        c => AllocatedFor(c.ClaimId));
                    decimal overdue = claims
                        .Where(c => c.DueDate < asOf.Date)
                        .Sum(c => c.Amount - AllocatedFor(c.ClaimId));
                    decimal advance = _receipts.Values
                        .Where(r => r.UnitId == unitId
                            && r.AdvanceFundKind == kind
                            && r.Status != OwnersReceiptStatus.Reversed)
                        .Sum(r => r.AdvanceRemaining);
                    rows.Add(new OwnersUnitFundPosition(kind, charged,
                        allocated, charged - allocated, overdue, advance));
                }
                return new OwnersUnitPosition(unitId, asOf.Date, rows,
                    rows.Sum(r => r.Charged),
                    rows.Sum(r => r.Allocated),
                    rows.Sum(r => r.Remaining),
                    rows.Sum(r => r.Overdue),
                    rows.Sum(r => r.AdvanceRemaining));
            }
        }

        /// <summary>
        /// أعمار متأخرات الاتحاد (أو وحدة) في تاريخ: غير
        /// مستحق، 1–30، 31–60، 61–90، أكثر من 90 يومًا.
        /// </summary>
        public OwnersArrearsAging ArrearsAging(
            DateTime asOf, string? unitId = null)
        {
            lock (_gate)
            {
                RequireDate(asOf, "تاريخ أعمار المتأخرات");
                return OwnersArrearsAgingBuilder.Build(
                    Claims(unitId, includeCancelled: false), asOf);
            }
        }

        // ---------- داخلي ----------
        private void ApplyAdvancesTo(ClaimState claim)
        {
            decimal remaining = claim.Amount;
            var sources = _receipts.Values
                .Where(r => r.UnitId == claim.UnitId
                    && r.AdvanceFundKind == claim.FundKind
                    && r.Status != OwnersReceiptStatus.Reversed
                    && r.AdvanceRemaining > 0m)
                .OrderBy(r => r.Date)
                .ThenBy(r => r.Number, StringComparer.Ordinal)
                .ToList();
            foreach (var source in sources)
            {
                if (remaining <= 0m) break;
                decimal take = Math.Min(remaining, source.AdvanceRemaining);
                source.AdvanceApplied += take;
                _allocations.Add(new AllocationState(source.Number,
                    claim.ClaimId, take, OwnersAllocationSource.Advance,
                    source.Date > claim.IssuedDate
                        ? source.Date : claim.IssuedDate));
                remaining -= take;
            }
        }

        private decimal AllocatedFor(string claimId) =>
            _allocations
                .Where(a => a.ClaimId == claimId && !a.IsReversed)
                .Sum(a => a.Amount);

        private OwnersClaimSnapshot Snapshot(ClaimState claim)
        {
            decimal allocated = AllocatedFor(claim.ClaimId);
            decimal remaining = claim.Amount - allocated;
            var status = claim.IsCancelled
                ? OwnersClaimStatus.Cancelled
                : remaining <= 0m ? OwnersClaimStatus.Paid
                : allocated > 0m ? OwnersClaimStatus.PartiallyPaid
                : OwnersClaimStatus.Open;
            return new OwnersClaimSnapshot(claim.ClaimId, claim.UnitId,
                claim.UnitLabel, claim.FundKind, claim.Title,
                claim.Amount, allocated, remaining, claim.DueDate,
                claim.IssuedDate, status, claim.CancelReason);
        }

        private OwnersReceiptSnapshot Snapshot(ReceiptState receipt)
        {
            var allocations = _allocations
                .Where(a => a.ReceiptNumber == receipt.Number)
                .OrderBy(a => a.AllocationDate)
                .ThenBy(a => _claims[a.ClaimId].DueDate)
                .ThenBy(a => a.ClaimId, StringComparer.Ordinal)
                .Select(a => new OwnersReceiptAllocation(a.ClaimId,
                    _claims[a.ClaimId].Title,
                    _claims[a.ClaimId].FundKind, a.Amount, a.Source,
                    a.AllocationDate, a.IsReversed))
                .ToList();
            return new OwnersReceiptSnapshot(receipt.Number,
                receipt.Sequence, receipt.UnitId, receipt.Amount,
                receipt.Date, receipt.Method, receipt.Reference,
                receipt.AdvanceFundKind, receipt.AdvanceOriginal,
                receipt.Status == OwnersReceiptStatus.Reversed
                    ? 0m : receipt.AdvanceRemaining,
                allocations, receipt.Status, receipt.ReversalNumber,
                receipt.ReversalDate, receipt.ReversalReason,
                receipt.IdempotencyKey);
        }

        private static OwnersAdvanceSnapshot AdvanceSnapshot(
            ReceiptState receipt)
        {
            bool reversed =
                receipt.Status == OwnersReceiptStatus.Reversed;
            return new OwnersAdvanceSnapshot(receipt.Number,
                receipt.UnitId, receipt.AdvanceFundKind,
                receipt.AdvanceOriginal,
                reversed ? 0m : receipt.AdvanceApplied,
                receipt.AdvanceRefunded,
                reversed ? 0m : receipt.AdvanceRemaining,
                receipt.Date, reversed);
        }

        private ClaimState RequireClaim(string claimId)
        {
            claimId = RequireText(claimId, "معرّف المطالبة");
            if (!_claims.TryGetValue(claimId, out var claim))
                throw new OwnersUnionFundException(
                    $"مطالبة غير موجودة: {claimId}.");
            return claim;
        }

        private ReceiptState RequireReceipt(string number)
        {
            number = RequireText(number, "رقم الإيصال");
            if (!_receipts.TryGetValue(number, out var receipt))
                throw new OwnersUnionFundException(
                    $"إيصال غير موجود: {number}.");
            return receipt;
        }

        private static int NextSequence(
            Dictionary<int, int> byYear, int year, int firstForFirstYear)
        {
            if (!byYear.TryGetValue(year, out int next))
                next = byYear.Count == 0 ? firstForFirstYear : 1;
            byYear[year] = next + 1;
            return next;
        }

        private static void RequireFund(OwnersFundKind kind)
        {
            if (!AllFunds.Contains(kind))
                throw new OwnersUnionFundException(
                    $"صندوق اتحاد ملاك غير معروف: {(int)kind}.");
        }

        private static void RequireMoney(decimal value, string label,
            bool allowZero = false, bool allowNegative = false)
        {
            if (value != Math.Round(value, 2,
                    MidpointRounding.AwayFromZero))
                throw new OwnersUnionFundException(
                    $"{label} يجب أن يكون بقرشين عشريين تمامًا — " +
                    "لا تقريب صامت لمبلغ مالي.");
            if (!allowNegative && value < 0m)
                throw new OwnersUnionFundException(
                    $"{label} لا يكون سالبًا.");
            if (!allowZero && value == 0m)
                throw new OwnersUnionFundException(
                    $"{label} يجب أن يكون أكبر من صفر.");
        }

        private static void RequireDate(DateTime value, string label)
        {
            if (value == default)
                throw new OwnersUnionFundException(
                    $"{label} مطلوب — لا تاريخ افتراضي صامت.");
        }

        private static string RequireText(string? value, string label)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new OwnersUnionFundException($"{label} مطلوب.");
            return value.Trim();
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string ValidatePrefix(string? prefix)
        {
            prefix = RequireText(prefix, "بادئة رقم الإيصال");
            if (prefix.Length > 12
                || prefix.Any(c => !char.IsLetterOrDigit(c) && c != '-'))
                throw new OwnersUnionFundException(
                    "بادئة رقم الإيصال حروف وأرقام وشرطة فقط، " +
                    "12 خانة على الأكثر.");
            return prefix;
        }

        private sealed class FundState
        {
            public FundState(OwnersFundKind kind, decimal opening)
            {
                Kind = kind;
                Opening = opening;
            }
            public OwnersFundKind Kind { get; }
            public decimal Opening { get; }
            public decimal ReceiptsIn { get; set; }
            public decimal ReversalsOut { get; set; }
            public decimal TransfersIn { get; set; }
            public decimal TransfersOut { get; set; }
            public decimal ExpensesOut { get; set; }
            public decimal AdvanceRefundsOut { get; set; }
            public decimal Balance => Opening + ReceiptsIn
                - ReversalsOut + TransfersIn - TransfersOut
                - ExpensesOut - AdvanceRefundsOut;
        }

        private sealed class ClaimState
        {
            public ClaimState(string claimId, string unitId,
                string? unitLabel, OwnersFundKind fundKind, string title,
                decimal amount, DateTime dueDate, DateTime issuedDate)
            {
                ClaimId = claimId;
                UnitId = unitId;
                UnitLabel = unitLabel;
                FundKind = fundKind;
                Title = title;
                Amount = amount;
                DueDate = dueDate;
                IssuedDate = issuedDate;
            }
            public string ClaimId { get; }
            public string UnitId { get; }
            public string? UnitLabel { get; }
            public OwnersFundKind FundKind { get; }
            public string Title { get; }
            public decimal Amount { get; }
            public DateTime DueDate { get; }
            public DateTime IssuedDate { get; }
            public bool IsCancelled { get; set; }
            public string? CancelReason { get; set; }
        }

        private sealed class ReceiptState
        {
            public ReceiptState(string number, int sequence, string unitId,
                decimal amount, DateTime date, string? method,
                string? reference, OwnersFundKind advanceFundKind,
                decimal advanceOriginal, string? idempotencyKey)
            {
                Number = number;
                Sequence = sequence;
                UnitId = unitId;
                Amount = amount;
                Date = date;
                Method = method;
                Reference = reference;
                AdvanceFundKind = advanceFundKind;
                AdvanceOriginal = advanceOriginal;
                IdempotencyKey = idempotencyKey;
            }
            public string Number { get; }
            public int Sequence { get; }
            public string UnitId { get; }
            public decimal Amount { get; }
            public DateTime Date { get; }
            public string? Method { get; }
            public string? Reference { get; }
            public OwnersFundKind AdvanceFundKind { get; }
            public decimal AdvanceOriginal { get; }
            public decimal AdvanceApplied { get; set; }
            public decimal AdvanceRefunded { get; set; }
            public decimal AdvanceRemaining =>
                AdvanceOriginal - AdvanceApplied - AdvanceRefunded;
            public OwnersReceiptStatus Status { get; set; } =
                OwnersReceiptStatus.Posted;
            public string? ReversalNumber { get; set; }
            public DateTime? ReversalDate { get; set; }
            public string? ReversalReason { get; set; }
            public string? IdempotencyKey { get; }
        }

        private sealed class AllocationState
        {
            public AllocationState(string receiptNumber, string claimId,
                decimal amount, OwnersAllocationSource source,
                DateTime allocationDate)
            {
                ReceiptNumber = receiptNumber;
                ClaimId = claimId;
                Amount = amount;
                Source = source;
                AllocationDate = allocationDate;
            }
            public string ReceiptNumber { get; }
            public string ClaimId { get; }
            public decimal Amount { get; }
            public OwnersAllocationSource Source { get; }
            public DateTime AllocationDate { get; }
            public bool IsReversed { get; set; }
        }
    }
}
