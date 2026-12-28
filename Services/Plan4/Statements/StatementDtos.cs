
namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// خطة 4 — مسار 10/20: ميزان مراجعة وقوائم مالية من قيود DTO فقط.
    /// طبقة نقية معزولة: لا قاعدة بيانات، لا واجهة، لا ربط بأي جدول أو
    /// خدمة قائمة. التصنيف المحاسبي يسافر مع سطر القيد نفسه، فلا تحتاج
    /// القوائم إلى شجرة حسابات خارجية. كل المبالغ <see cref="decimal"/>
    /// بمنزلتين عشريتين كحد أقصى، ولا تقريب صامت أبدًا.
    /// </summary>

    /// <summary>
    /// تصنيف الحساب كما يظهر في القوائم. تكلفة المشروع المباشرة منفصلة
    /// عن المصروف التشغيلي لأن مجمل ربح المشروع = إيراده − تكلفته
    /// المباشرة فقط، والمصروفات التشغيلية تأتي بعد المجمل.
    /// </summary>
    public enum StatementAccountCategory
    {
        Asset,              // أصول — طبيعتها مدين
        Liability,          // التزامات — طبيعتها دائن
        Equity,             // حقوق ملكية — طبيعتها دائن
        Revenue,            // إيرادات — طبيعتها دائن
        ProjectCost,        // تكلفة مشروع مباشرة — طبيعتها مدين
        OperatingExpense    // مصروفات تشغيلية — طبيعتها مدين
    }

    /// <summary>حالة القيد الداخل إلى القوائم.</summary>
    public enum StatementEntryStatus
    {
        Draft,    // مسودة — تُستبعد من كل القوائم والتحقق، وتُعدّ فقط
        Posted,   // مرحّل — يدخل القوائم
        Reversed  // معكوس — يدخل مع قيده العكسي فيصفران معًا (أثر تدقيق)
    }

    /// <summary>
    /// سطر قيد DTO: جانب واحد فقط (مدين أو دائن) بمبلغ موجب.
    /// <see cref="ProjectId"/> بُعد المشروع لأسطر الإيراد وتكلفة المشروع؛
    /// غيابه يعني «غير مخصص لمشروع» ويظهر صراحة في مجمل المشروعات
    /// ولا يُفرض على أي مشروع.
    /// </summary>
    public sealed record StatementLineDto(
        string AccountCode,
        string AccountName,
        StatementAccountCategory Category,
        decimal Debit,
        decimal Credit,
        string? ProjectId = null,
        string? ProjectName = null)
    {
        public static StatementLineDto DebitLine(
            string accountCode, string accountName,
            StatementAccountCategory category, decimal amount,
            string? projectId = null, string? projectName = null) =>
            new(accountCode, accountName, category, amount, 0m,
                projectId, projectName);

        public static StatementLineDto CreditLine(
            string accountCode, string accountName,
            StatementAccountCategory category, decimal amount,
            string? projectId = null, string? projectName = null) =>
            new(accountCode, accountName, category, 0m, amount,
                projectId, projectName);
    }

    /// <summary>
    /// قيد يومية DTO. <see cref="IsClosing"/> يميّز قيد الإقفال: يدخل
    /// ميزان المراجعة والمركز المالي (ينقل النتيجة لحقوق الملكية)،
    /// ويُستبعد من قائمة الدخل ومجمل المشروع حتى لا يُصفّرهما.
    /// </summary>
    public sealed record StatementEntryDto(
        string Id,
        DateTime Date,
        IReadOnlyList<StatementLineDto> Lines,
        StatementEntryStatus Status = StatementEntryStatus.Posted,
        bool IsClosing = false,
        string? Reference = null)
    {
        public decimal TotalDebit
        {
            get
            {
                var total = 0m;
                if (Lines is not null)
                    foreach (var line in Lines)
                        if (line is not null) total += line.Debit;
                return total;
            }
        }

        public decimal TotalCredit
        {
            get
            {
                var total = 0m;
                if (Lines is not null)
                    foreach (var line in Lines)
                        if (line is not null) total += line.Credit;
                return total;
            }
        }

        /// <summary>توازن تام: مدين = دائن وموجب.</summary>
        public bool IsBalanced => TotalDebit == TotalCredit && TotalDebit > 0m;
    }

    /// <summary>فترة شاملة الطرفين؛ التواريخ تُختزل لليوم فقط.</summary>
    public sealed record StatementPeriod
    {
        public StatementPeriod(DateTime from, DateTime to)
        {
            if (from.Date > to.Date)
                throw new ArgumentException(
                    "بداية الفترة بعد نهايتها.", nameof(from));
            From = from.Date;
            To = to.Date;
        }

        public DateTime From { get; }
        public DateTime To { get; }

        public bool Contains(DateTime date) =>
            date.Date >= From && date.Date <= To;
    }

    // ---------- التحقق من التوازن ----------

    public enum StatementIssueKind
    {
        NullEntry,
        NullLine,
        MissingEntryId,
        DuplicateEntryId,
        TooFewLines,
        UnbalancedEntry,
        MissingAccountCode,
        MissingAccountName,
        UndefinedCategory,
        NegativeAmount,
        BothSidesAmount,
        ZeroAmount,
        TooManyDecimals,
        AccountDefinitionConflict,
        ProjectNameConflict
    }

    /// <summary>ملاحظة تحقق واحدة بالعربية؛ وجودها يجعل النتيجة غير صالحة للاعتماد.</summary>
    public sealed record StatementIssue(
        StatementIssueKind Kind,
        string? EntryId,
        string? AccountCode,
        string MessageAr);

    /// <summary>قيد غير متوازن بفرقه الموقّع (مدين − دائن).</summary>
    public sealed record UnbalancedEntryDto(
        string EntryId,
        DateTime Date,
        decimal TotalDebit,
        decimal TotalCredit)
    {
        public decimal Difference => TotalDebit - TotalCredit;
    }

    /// <summary>
    /// نتيجة التحقق من توازن القيود الداخلة في نطاق تقرير ما.
    /// التوازن لا يكفي فيه تساوي الإجمالي: قيدان غير متوازنين قد
    /// يتعادلان صدفة، لذلك يُشترط خلوّ قائمة القيود غير المتوازنة.
    /// المسودات وقيود الإقفال المستبعدة (في قائمة الدخل) تُعدّ ولا
    /// تدخل الإجماليات.
    /// </summary>
    public sealed record BalanceVerification(
        int CheckedEntryCount,
        int ExcludedDraftCount,
        int ExcludedClosingCount,
        decimal TotalDebit,
        decimal TotalCredit,
        IReadOnlyList<UnbalancedEntryDto> UnbalancedEntries,
        IReadOnlyList<StatementIssue> Issues)
    {
        public decimal Difference => TotalDebit - TotalCredit;

        public bool IsBalanced =>
            Difference == 0m && UnbalancedEntries.Count == 0;

        /// <summary>صالحة للاعتماد: متوازنة وبلا أي ملاحظة تحقق.</summary>
        public bool IsValid => IsBalanced && Issues.Count == 0;
    }

    // ---------- ميزان المراجعة ----------

    /// <summary>
    /// سطر ميزان مراجعة: حركة الحساب حتى التاريخ ورصيده في عمود واحد.
    /// الحساب ذو الحركة والرصيد الصفري يظهر (حركته معلومة)، والحساب
    /// المقابل (مجمع إهلاك) يظهر في عمود الدائن كما هو.
    /// </summary>
    public sealed record TrialBalanceRowDto(
        string AccountCode,
        string AccountName,
        StatementAccountCategory Category,
        decimal DebitMovement,
        decimal CreditMovement)
    {
        /// <summary>صافي مدين موقّع: موجب = رصيد مدين، سالب = رصيد دائن.</summary>
        public decimal NetDebit => DebitMovement - CreditMovement;
        public decimal DebitBalance => NetDebit > 0m ? NetDebit : 0m;
        public decimal CreditBalance => NetDebit < 0m ? -NetDebit : 0m;
    }

    public sealed record TrialBalanceDto(
        DateTime AsOf,
        IReadOnlyList<TrialBalanceRowDto> Rows,
        decimal TotalDebitMovement,
        decimal TotalCreditMovement,
        decimal TotalDebitBalances,
        decimal TotalCreditBalances,
        BalanceVerification Verification)
    {
        public decimal Difference => TotalDebitBalances - TotalCreditBalances;
        public bool IsBalanced => Difference == 0m && Verification.IsBalanced;
    }

    // ---------- قائمة الدخل ----------

    /// <summary>سطر قائمة: المبلغ باتجاه قسمه الطبيعي، والمقابل يظهر سالبًا داخل قسمه.</summary>
    public sealed record StatementAccountLineDto(
        string AccountCode,
        string AccountName,
        StatementAccountCategory Category,
        decimal Amount);

    /// <summary>
    /// قائمة دخل لفترة: الإيرادات − تكاليف المشروعات المباشرة =
    /// مجمل الربح، ثم − المصروفات التشغيلية = صافي الربح (أو خسارة).
    /// قيود الإقفال مستبعدة حتى لا تُصفّر القائمة.
    /// </summary>
    public sealed record IncomeStatementDto(
        StatementPeriod Period,
        IReadOnlyList<StatementAccountLineDto> RevenueLines,
        IReadOnlyList<StatementAccountLineDto> ProjectCostLines,
        IReadOnlyList<StatementAccountLineDto> OperatingExpenseLines,
        decimal TotalRevenue,
        decimal TotalProjectCost,
        decimal TotalOperatingExpense,
        BalanceVerification Verification)
    {
        public decimal GrossProfit => TotalRevenue - TotalProjectCost;
        public decimal NetProfit => GrossProfit - TotalOperatingExpense;
        public bool IsProfit => NetProfit >= 0m;

        /// <summary>هامش المجمل كنسبة (0.40 = 40٪)؛ null إذا لم توجد إيرادات موجبة.</summary>
        public decimal? GrossMarginRatio =>
            TotalRevenue > 0m ? GrossProfit / TotalRevenue : null;
    }

    // ---------- قائمة المركز المالي ----------

    /// <summary>
    /// مركز مالي حتى تاريخ: الأصول في مقابل الالتزامات + حقوق الملكية
    /// + نتيجة الفترة غير المقفلة بعد (إيرادات − تكاليف مشروعات −
    /// مصروفات تشغيلية تراكميًا). بعد قيد الإقفال تصفر النتيجة وتنتقل
    /// للأرباح المرحّلة داخل حقوق الملكية، وتظل القائمة متوازنة.
    /// </summary>
    public sealed record FinancialPositionDto(
        DateTime AsOf,
        IReadOnlyList<StatementAccountLineDto> AssetLines,
        IReadOnlyList<StatementAccountLineDto> LiabilityLines,
        IReadOnlyList<StatementAccountLineDto> EquityLines,
        decimal TotalAssets,
        decimal TotalLiabilities,
        decimal TotalEquity,
        decimal UnclosedPeriodResult,
        BalanceVerification Verification)
    {
        public decimal TotalLiabilitiesEquityAndResult =>
            TotalLiabilities + TotalEquity + UnclosedPeriodResult;

        public decimal Difference =>
            TotalAssets - TotalLiabilitiesEquityAndResult;

        public bool IsBalanced => Difference == 0m && Verification.IsBalanced;
    }

    // ---------- مجمل ربح المشروعات ----------

    /// <summary>مجمل مشروع واحد مع تفصيل حساباته (إيراد/تكلفة).</summary>
    public sealed record ProjectGrossRowDto(
        string ProjectId,
        string? ProjectName,
        decimal Revenue,
        decimal ProjectCost,
        IReadOnlyList<StatementAccountLineDto> Lines)
    {
        public decimal GrossProfit => Revenue - ProjectCost;

        /// <summary>هامش مجمل المشروع كنسبة؛ null بلا إيرادات موجبة.</summary>
        public decimal? GrossMarginRatio =>
            Revenue > 0m ? GrossProfit / Revenue : null;
    }

    /// <summary>
    /// مجمل ربح المشروعات لفترة. الإيراد/التكلفة بلا مشروع يظهر في
    /// «غير المخصص» صراحة، فيتطابق إجمالي المجمل هنا مع مجمل قائمة
    /// الدخل لنفس الفترة دائمًا. المصروفات التشغيلية خارج المجمل.
    /// </summary>
    public sealed record ProjectGrossStatementDto(
        StatementPeriod Period,
        IReadOnlyList<ProjectGrossRowDto> Projects,
        decimal UnallocatedRevenue,
        decimal UnallocatedProjectCost,
        decimal TotalRevenue,
        decimal TotalProjectCost,
        BalanceVerification Verification)
    {
        public decimal UnallocatedGrossProfit =>
            UnallocatedRevenue - UnallocatedProjectCost;

        public decimal TotalGrossProfit => TotalRevenue - TotalProjectCost;
    }

    // ---------- الحزمة والمطابقة ----------

    /// <summary>فحص مطابقة واحد بين قائمتين؛ الفرق يظهر ولا يُسوّى صامتًا.</summary>
    public sealed record ReconciliationCheckDto(
        string NameAr,
        decimal Left,
        decimal Right)
    {
        public decimal Difference => Left - Right;
        public bool IsPassed => Difference == 0m;
    }

    /// <summary>
    /// حزمة قوائم فترة واحدة: ميزان ومركز حتى نهاية الفترة، ودخل
    /// ومجمل مشروعات عن الفترة، مع تحقق شامل (بقيود الإقفال) وفحوص
    /// مطابقة بين القوائم.
    /// </summary>
    public sealed record StatementPackageDto(
        StatementPeriod Period,
        TrialBalanceDto TrialBalance,
        IncomeStatementDto IncomeStatement,
        FinancialPositionDto FinancialPosition,
        ProjectGrossStatementDto ProjectGross,
        BalanceVerification Verification,
        IReadOnlyList<ReconciliationCheckDto> Reconciliation)
    {
        public bool IsReconciled
        {
            get
            {
                if (!Verification.IsValid) return false;
                foreach (var check in Reconciliation)
                    if (!check.IsPassed) return false;
                return true;
            }
        }
    }
}
