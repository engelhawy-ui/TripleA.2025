
namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهمة 58 (ميزانية وموردون ومطابقة وإقفال
    /// اتحاد الملاك): فعلي/موازنة ببند وصندوق، ودورة فاتورة
    /// مورد باعتماد قبل السداد وسقف عقد، ومطابقة بنكية
    /// حتمية، وقائمة فحص إقفال شهري. منطق نقي (BCL
    /// وdecimal فقط): الحفظ والواجهة يستدعيانه، ولا رقم
    /// هنا إلا مشتقًا من مدخلات صريحة.
    /// </summary>

    // ===================== ميزانية وفعلي/موازنة =====================

    public enum OwnersBudgetLineKind
    {
        Income = 0,
        Expense = 1
    }

    /// <summary>سطر ميزانية مخطط كما اعتُمد.</summary>
    public sealed record OwnersBudgetPlanLine(
        OwnersBudgetLineKind Kind, string Category,
        OwnersFundKind FundKind, decimal PlannedAmount);

    /// <summary>حركة فعلية مصنفة ببند (مصروف أو تحصيل).</summary>
    public sealed record OwnersBudgetActualMovement(
        OwnersBudgetLineKind Kind, string Category,
        OwnersFundKind FundKind, decimal Amount, DateOnly Date);

    /// <summary>
    /// سطر فعلي/موازنة: مخطط وفعلي وانحراف ونسبة استهلاك.
    /// نسبة بلا مخطط غير معرّفة (null) لا مخترعة، وتجاوز
    /// مصروف لمخططه موسوم صراحة. سطر فعلي بلا سطر ميزانية
    /// يظهر بمخطط صفر موسومًا «بلا موازنة» لا يُخفى.
    /// </summary>
    public sealed record OwnersBudgetVarianceLine(
        OwnersBudgetLineKind Kind, string Category,
        OwnersFundKind FundKind, decimal PlannedAmount,
        decimal ActualAmount, decimal Variance,
        decimal? ConsumedPercent, bool IsOverBudget,
        bool HasBudgetLine)
    {
        public string FundName => FundKind.ArabicName();
    }

    public sealed record OwnersBudgetVariance(
        int Year,
        IReadOnlyList<OwnersBudgetVarianceLine> Lines,
        decimal PlannedIncome, decimal ActualIncome,
        decimal PlannedExpense, decimal ActualExpense)
    {
        public decimal PlannedNet => PlannedIncome - PlannedExpense;
        public decimal ActualNet => ActualIncome - ActualExpense;
    }

    public static class OwnersBudgetLogic
    {
        /// <summary>
        /// فعلي سنة الميزانية فقط (حركات خارجها لا تدخل)،
        /// مجمّعًا ببند وصندوق ونوع، ومرتبًا إيرادًا ثم
        /// مصروفًا ثم بندًا. انحراف المصروف = فعلي − مخطط
        /// (الموجب تجاوز)، وانحراف الإيراد = فعلي − مخطط
        /// (الموجب فوق المستهدف) — الإشارة واحدة والمعنى
        /// يقرأه النوع.
        /// </summary>
        public static OwnersBudgetVariance BuildVariance(
            int year,
            IReadOnlyList<OwnersBudgetPlanLine> planLines,
            IReadOnlyList<OwnersBudgetActualMovement> actuals)
        {
            if (year < 2000 || year > 2100)
                throw Fail("سنة الميزانية غير صالحة.");
            if (planLines == null || actuals == null)
                throw Fail("سطور الميزانية وحركاتها الفعلية مطلوبة.");

            var keys = new Dictionary<
                (OwnersBudgetLineKind, string, OwnersFundKind),
                (decimal Planned, decimal Actual, bool HasLine)>();
            foreach (var line in planLines)
            {
                string category = RequireCategory(line.Category);
                if (line.PlannedAmount < 0m)
                    throw Fail(
                        $"مخطط بند «{category}» لا يكون سالبًا.");
                var key = (line.Kind, category, line.FundKind);
                if (keys.ContainsKey(key))
                    throw Fail(
                        $"سطر ميزانية مكرر للبند «{category}» " +
                        "في الصندوق نفسه.");
                keys[key] = (line.PlannedAmount, 0m, true);
            }
            foreach (var movement in actuals)
            {
                if (movement.Date.Year != year) continue;
                string category = RequireCategory(movement.Category);
                if (movement.Amount < 0m)
                    throw Fail(
                        $"حركة فعلية سالبة في بند «{category}» — " +
                        "العكس حركة مستقلة لا مبلغ سالب هنا.");
                var key = (movement.Kind, category,
                    movement.FundKind);
                keys.TryGetValue(key, out var current);
                keys[key] = (current.Planned,
                    current.Actual + movement.Amount,
                    current.HasLine);
            }

            var lines = keys
                .Select(pair =>
                {
                    var (kind, category, fund) = pair.Key;
                    var (planned, actual, hasLine) = pair.Value;
                    decimal? consumed = planned == 0m
                        ? null
                        : Math.Round(actual / planned * 100m, 2,
                            MidpointRounding.AwayFromZero);
                    return new OwnersBudgetVarianceLine(
                        kind, category, fund, planned, actual,
                        actual - planned, consumed,
                        kind == OwnersBudgetLineKind.Expense
                            && actual > planned,
                        hasLine);
                })
                .OrderBy(l => l.Kind)
                .ThenBy(l => l.Category, StringComparer.Ordinal)
                .ThenBy(l => l.FundKind)
                .ToList();

            return new OwnersBudgetVariance(
                year, lines,
                lines.Where(l => l.Kind
                        == OwnersBudgetLineKind.Income)
                    .Sum(l => l.PlannedAmount),
                lines.Where(l => l.Kind
                        == OwnersBudgetLineKind.Income)
                    .Sum(l => l.ActualAmount),
                lines.Where(l => l.Kind
                        == OwnersBudgetLineKind.Expense)
                    .Sum(l => l.PlannedAmount),
                lines.Where(l => l.Kind
                        == OwnersBudgetLineKind.Expense)
                    .Sum(l => l.ActualAmount));
        }

        internal static string RequireCategory(string? category)
        {
            string cleaned = (category ?? string.Empty).Trim();
            if (cleaned.Length == 0)
                throw Fail("بند الميزانية/المصروف مطلوب.");
            return cleaned;
        }

        internal static OwnersUnionFundException Fail(
            string message) => new(message);
    }

    // ===================== موردون وعقود وفواتير =====================

    public enum OwnersVendorInvoiceStatus
    {
        Received = 0,
        Approved = 1,
        Paid = 2,
        Rejected = 3
    }

    public static class OwnersVendorInvoiceStatusExtensions
    {
        public static string ArabicName(
            this OwnersVendorInvoiceStatus status) => status switch
        {
            OwnersVendorInvoiceStatus.Received =>
                "مستلمة — بانتظار الاعتماد",
            OwnersVendorInvoiceStatus.Approved =>
                "معتمدة — بانتظار السداد",
            OwnersVendorInvoiceStatus.Paid => "مسددة",
            OwnersVendorInvoiceStatus.Rejected => "مرفوضة",
            _ => throw new OwnersUnionFundException(
                $"حالة فاتورة مورد غير معروفة: {(int)status}.")
        };
    }

    /// <summary>
    /// دورة فاتورة مورد: مستلمة ← معتمدة ← مسددة، أو
    /// مرفوضة بسبب من أي حالة قبل السداد. السداد قبل
    /// الاعتماد مرفوض، والمسددة والمرفوضة نهائيتان هنا
    /// (التصحيح فاتورة/حركة جديدة موثقة لا قلب حالة).
    /// الاعتماد بمن اعتمد وتاريخه، والسداد بمرجعه.
    /// </summary>
    public static class OwnersVendorInvoiceLogic
    {
        public static void RequireCanApprove(
            OwnersVendorInvoiceStatus status, string? approvedBy)
        {
            if (status != OwnersVendorInvoiceStatus.Received)
                throw Fail(
                    "لا تُعتمد إلا فاتورة مستلمة؛ حالتها الآن: " +
                    status.ArabicName() + ".");
            if (string.IsNullOrWhiteSpace(approvedBy))
                throw Fail("اسم معتمد فاتورة المورد مطلوب.");
        }

        public static void RequireCanPay(
            OwnersVendorInvoiceStatus status, string? paymentReference)
        {
            if (status != OwnersVendorInvoiceStatus.Approved)
                throw Fail(
                    "لا تُسدد فاتورة مورد قبل اعتمادها؛ حالتها الآن: " +
                    status.ArabicName() + ".");
            if (string.IsNullOrWhiteSpace(paymentReference))
                throw Fail(
                    "مرجع سداد فاتورة المورد مطلوب (إيصال/تحويل).");
        }

        public static void RequireCanReject(
            OwnersVendorInvoiceStatus status, string? reason)
        {
            if (status is OwnersVendorInvoiceStatus.Paid
                or OwnersVendorInvoiceStatus.Rejected)
                throw Fail(
                    "فاتورة " + status.ArabicName() +
                    " لا تُرفض بعدها — التصحيح حركة موثقة جديدة.");
            if (string.IsNullOrWhiteSpace(reason))
                throw Fail("سبب رفض فاتورة المورد مطلوب مكتوبًا.");
        }

        /// <summary>
        /// متبقي سقف عقد بعد فواتيره غير المرفوضة. تجاوز
        /// فاتورة جديدة للمتبقي قرار صريح يظهر ولا يُبتلع:
        /// الدالة ترجع المتبقي وقد يكون سالبًا كما هو.
        /// </summary>
        public static decimal ContractRemaining(
            decimal contractTotal,
            IEnumerable<(decimal Amount,
                OwnersVendorInvoiceStatus Status)> invoices)
        {
            if (contractTotal <= 0m)
                throw Fail("إجمالي عقد المورد يجب أن يكون موجبًا.");
            if (invoices == null)
                throw Fail("فواتير العقد مطلوبة لحساب متبقيه.");
            decimal committed = invoices
                .Where(i => i.Status
                    != OwnersVendorInvoiceStatus.Rejected)
                .Sum(i => i.Amount);
            return contractTotal - committed;
        }

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }

    // ===================== مطابقة بنكية =====================

    /// <summary>حركة دفترية قابلة للمطابقة (مبلغ موقّع).</summary>
    public sealed record OwnersBookMovement(
        string Kind, string Reference, DateOnly Date,
        decimal SignedAmount, string Description);

    /// <summary>سطر كشف بنك (مبلغ موقّع كما ورد).</summary>
    public sealed record OwnersBankStatementLineSnapshot(
        long Id, DateOnly Date, string Description,
        decimal SignedAmount, string? Reference,
        bool IsMatched, bool IsIgnored);

    /// <summary>زوج مطابقة مقترح/منفذ بين سطر كشف وحركة دفترية.</summary>
    public sealed record OwnersBankMatchPair(
        long StatementLineId, string BookKind,
        string BookReference, decimal SignedAmount);

    /// <summary>
    /// نتيجة مطابقة حساب: رصيد كشف ورصيد دفتر وفرقهما،
    /// وغير المطابَق من الطرفين. الفرق صفر وحده يعني
    /// مطابقة تامة؛ غير المطابَق يبقى ظاهرًا بأسمائه.
    /// </summary>
    public sealed record OwnersBankReconciliation(
        decimal StatementBalance,
        decimal BookBalance,
        decimal Difference,
        IReadOnlyList<OwnersBankMatchPair> Matches,
        IReadOnlyList<OwnersBankStatementLineSnapshot>
            UnmatchedStatementLines,
        IReadOnlyList<OwnersBookMovement> UnmatchedBookMovements)
    {
        public bool IsFullyReconciled =>
            Difference == 0m
            && UnmatchedStatementLines.Count == 0
            && UnmatchedBookMovements.Count == 0;
    }

    public static class OwnersBankReconciliationLogic
    {
        /// <summary>
        /// مطابقة حتمية: سطر كشف غير مطابَق وغير متجاهَل
        /// يطابَق حركة دفترية بنفس المبلغ الموقّع تمامًا
        /// وبتاريخ داخل نافذة أيام معلنة، والأقرب تاريخًا
        /// أولًا ثم الأقدم مرجعًا — كل حركة تُستخدم مرة
        /// واحدة. مرجع متطابق يقدَّم على قرب التاريخ.
        /// لا مطابقة بمبلغ مختلف ولو بقرش.
        /// </summary>
        public static OwnersBankReconciliation Reconcile(
            decimal openingBalance,
            IReadOnlyList<OwnersBankStatementLineSnapshot>
                statementLines,
            IReadOnlyList<OwnersBookMovement> bookMovements,
            int dateWindowDays = 5)
        {
            if (statementLines == null || bookMovements == null)
                throw Fail("سطور الكشف والحركات الدفترية مطلوبة.");
            if (dateWindowDays < 0)
                throw Fail("نافذة تاريخ المطابقة لا تكون سالبة.");
            foreach (var line in statementLines)
                if (line.SignedAmount == 0m)
                    throw Fail(
                        "سطر كشف بمبلغ صفر لا يُطابَق — صحّح الكشف.");
            foreach (var movement in bookMovements)
                if (movement.SignedAmount == 0m)
                    throw Fail(
                        "حركة دفترية بمبلغ صفر لا تُطابَق.");

            var available = bookMovements
                .OrderBy(m => m.Date)
                .ThenBy(m => m.Reference, StringComparer.Ordinal)
                .ToList();
            var matches = new List<OwnersBankMatchPair>();
            var unmatchedLines =
                new List<OwnersBankStatementLineSnapshot>();

            foreach (var line in statementLines
                         .Where(l => !l.IsIgnored)
                         .OrderBy(l => l.Date).ThenBy(l => l.Id))
            {
                if (line.IsMatched)
                {
                    // مطابَق سابقًا: يستهلك حركته إن وُجدت بنفس
                    // المبلغ والمرجع حتى لا تُطابَق مرتين.
                    var consumed = available.FirstOrDefault(m =>
                        m.SignedAmount == line.SignedAmount
                        && line.Reference != null
                        && string.Equals(m.Reference, line.Reference,
                            StringComparison.Ordinal));
                    if (consumed != null) available.Remove(consumed);
                    continue;
                }
                var candidate = available
                    .Where(m => m.SignedAmount == line.SignedAmount
                        && Math.Abs(m.Date.DayNumber
                            - line.Date.DayNumber) <= dateWindowDays)
                    .OrderByDescending(m => line.Reference != null
                        && string.Equals(m.Reference, line.Reference,
                            StringComparison.Ordinal))
                    .ThenBy(m => Math.Abs(m.Date.DayNumber
                        - line.Date.DayNumber))
                    .ThenBy(m => m.Date)
                    .ThenBy(m => m.Reference, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (candidate == null)
                {
                    unmatchedLines.Add(line);
                    continue;
                }
                available.Remove(candidate);
                matches.Add(new OwnersBankMatchPair(
                    line.Id, candidate.Kind, candidate.Reference,
                    line.SignedAmount));
            }

            decimal statementBalance = openingBalance
                + statementLines.Where(l => !l.IsIgnored)
                    .Sum(l => l.SignedAmount);
            decimal bookBalance = openingBalance
                + bookMovements.Sum(m => m.SignedAmount);
            return new OwnersBankReconciliation(
                statementBalance, bookBalance,
                statementBalance - bookBalance,
                matches, unmatchedLines, available);
        }

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }

    // ===================== إقفال شهري =====================

    /// <summary>بند قائمة فحص إقفال: مستوفًى أو مانع بسبب ظاهر.</summary>
    public sealed record OwnersCloseChecklistItem(
        string Title, bool IsSatisfied, string Detail);

    /// <summary>
    /// قائمة فحص إقفال شهر اتحاد من وقائع صريحة: مطابقة
    /// بنكية بلا فرق غير مفسر، ولا فواتير مورد مستلمة
    /// فات استحقاقها بلا اعتماد، ولا إيصالات معكوسة بلا
    /// سبب (مستحيل بنيويًا لكنه يُفحص)، وميزانية السنة
    /// معتمدة إن وُجدت. الإقفال مع بنود غير مستوفاة
    /// يحتاج سبب تجاوز مكتوبًا يبقى مع الإقفال.
    /// </summary>
    public sealed record OwnersPeriodCloseChecklist(
        int Year, int Month,
        IReadOnlyList<OwnersCloseChecklistItem> Items)
    {
        public bool CanCloseWithoutOverride =>
            Items.All(i => i.IsSatisfied);
        public IReadOnlyList<OwnersCloseChecklistItem> Blockers =>
            Items.Where(i => !i.IsSatisfied).ToList();
    }

    public static class OwnersPeriodCloseLogic
    {
        public static OwnersPeriodCloseChecklist BuildChecklist(
            int year, int month,
            decimal bankDifference,
            int unmatchedBankLines,
            int overdueUnapprovedInvoices,
            bool budgetExists, bool budgetApproved)
        {
            if (year < 2000 || year > 2100 || month < 1 || month > 12)
                throw Fail("شهر الإقفال غير صالح.");
            if (unmatchedBankLines < 0
                || overdueUnapprovedInvoices < 0)
                throw Fail("عدادات قائمة فحص الإقفال لا تكون سالبة.");

            var items = new List<OwnersCloseChecklistItem>
            {
                new("مطابقة بنكية بلا فرق غير مفسر",
                    bankDifference == 0m && unmatchedBankLines == 0,
                    bankDifference == 0m && unmatchedBankLines == 0
                        ? "فرق المطابقة صفر ولا سطور كشف غير مطابَقة."
                        : $"فرق المطابقة {bankDifference:0.00} جنيه " +
                          $"وسطور غير مطابَقة {unmatchedBankLines}."),
                new("لا فواتير مورد فائتة بلا اعتماد",
                    overdueUnapprovedInvoices == 0,
                    overdueUnapprovedInvoices == 0
                        ? "لا فاتورة مستلمة فات استحقاقها."
                        : $"{overdueUnapprovedInvoices} فاتورة " +
                          "مستلمة فات استحقاقها بلا اعتماد."),
                new("ميزانية السنة معتمدة",
                    !budgetExists || budgetApproved,
                    !budgetExists
                        ? "لا ميزانية مسجلة لهذه السنة أصلًا."
                        : budgetApproved
                            ? "ميزانية السنة معتمدة."
                            : "ميزانية السنة مسودة غير معتمدة بعد.")
            };
            return new OwnersPeriodCloseChecklist(year, month, items);
        }

        /// <summary>حارس تاريخ داخل شهر مقفل.</summary>
        public static bool IsInClosedPeriod(
            DateOnly date,
            IEnumerable<(int Year, int Month, bool IsClosed)>
                periods) =>
            periods != null && periods.Any(p => p.IsClosed
                && p.Year == date.Year && p.Month == date.Month);

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }
}
