
namespace SimpleAccountingAppNew.Services.Plan4.Partners
{
    // خطة 4 — مسار الشركاء (18/20): منطق نقي بلا قاعدة بيانات
    // ولا واجهة ولا حالة. كل النقود decimal وبدقة قرش (خانتان)،
    // وكل الحسابات BCL فقط. لا يقرأ هذا المسار بيانات حقيقية
    // ولا يكتبها؛ المدخلات قيم مؤرخة يمررها المستدعي، والمخرجات
    // كشوف وتوزيعات قابلة للمراجعة قبل أي قيد فعلي.
    //
    // اصطلاحات ثابتة في المسار كله:
    // - الفترة شاملة الطرفين [From, ToInclusive].
    // - حركة رأس المال سارية من يومها نفسه: مساهمة بتاريخ يوم
    //   تدخل وزن ذلك اليوم، وردّ رأس مال بتاريخ يوم يخرج من
    //   وزن ذلك اليوم. حركات اليوم الواحد تُصفّى معًا (لا ترتيب
    //   داخل اليوم).
    // - الأرصدة الافتتاحية هي الرصيد قبل أقدم حركة/قيد مُمرَّر؛
    //   ما قبل الفترة يُرحَّل إلى افتتاحي الفترة، وما بعدها لا
    //   يدخل كشفها ولا وزنها.
    // - رأس المال لا يكون سالبًا أبدًا؛ الحساب الجاري قد يكون
    //   مدينًا (سالبًا) ويُعلن ذلك صراحة لا يُخفى.
    // - المبالغ النقدية المدخلة يجب أن تكون بالقرش تمامًا؛
    //   مبلغ بكسور أصغر من قرش يُرفض ولا يُقرَّب صامتًا.

    /// <summary>فترة شاملة الطرفين بأيام تقويمية كاملة.</summary>
    public sealed record Plan4Period(DateOnly From, DateOnly ToInclusive)
    {
        /// <summary>عدد أيام الفترة شاملًا الطرفين (سالب إن كانت مقلوبة).</summary>
        public int Days => ToInclusive.DayNumber - From.DayNumber + 1;

        public bool Contains(DateOnly date) =>
            date >= From && date <= ToInclusive;
    }

    /// <summary>شريك في حساب التوزيع والكشف.</summary>
    public sealed record Plan4Partner(int PartnerId, string Name);

    /// <summary>
    /// رصيدا شريك قبل أقدم حركة/قيد مُمرَّر: رأس مال (لا سالب)
    /// وحساب جارٍ موقّع (موجب دائن للشريك، سالب مدين عليه).
    /// شريك بلا سطر افتتاحي يبدأ من صفر في الحسابين.
    /// </summary>
    public sealed record Plan4OpeningBalances(
        int PartnerId, decimal Capital, decimal Current);

    /// <summary>نوع حركة رأس المال.</summary>
    public enum Plan4CapitalMovementKind
    {
        /// <summary>مساهمة رأس مال (+).</summary>
        Contribution = 0,

        /// <summary>ردّ رأس مال للشريك (−)، لا مسحوبات.</summary>
        ReturnOfCapital = 1
    }

    /// <summary>
    /// حركة رأس مال مؤرخة. Amount مقدار موجب بالقرش دائمًا،
    /// والإشارة تُشتق من النوع حتى لا تنقلب بيد المُدخل.
    /// </summary>
    public sealed record Plan4CapitalMovement(
        string Id,
        int PartnerId,
        DateOnly Date,
        Plan4CapitalMovementKind Kind,
        decimal Amount,
        string? Description = null)
    {
        public decimal SignedAmount =>
            Kind == Plan4CapitalMovementKind.Contribution
                ? Math.Abs(Amount)
                : -Math.Abs(Amount);
    }

    /// <summary>نوع قيد الحساب الجاري للشريك.</summary>
    public enum Plan4CurrentEntryKind
    {
        /// <summary>نصيب ربح دائن (+).</summary>
        ProfitShare = 0,

        /// <summary>نصيب خسارة مدين (−).</summary>
        LossShare = 1,

        /// <summary>مقابل عمل الشريك العامل دائن (+).</summary>
        WorkCompensation = 2,

        /// <summary>فائدة/عائد على رأس المال دائن (+).</summary>
        InterestOnCapital = 3,

        /// <summary>مسحوبات نقدية مدين (−): توزيع لا مصروف.</summary>
        Drawings = 4,

        /// <summary>بضاعة/أصل مسحوب بقيمته مدين (−).</summary>
        GoodsDrawn = 5,

        /// <summary>تسوية موقّعة كما تُدخل (+ أو −).</summary>
        Adjustment = 6
    }

    /// <summary>
    /// قيد حساب جارٍ مؤرخ. Amount مقدار موجب بالقرش لكل الأنواع
    /// إلا التسوية فموقّعة؛ والإشارة الفعلية في SignedAmount.
    /// </summary>
    public sealed record Plan4CurrentEntry(
        string Id,
        int PartnerId,
        DateOnly Date,
        Plan4CurrentEntryKind Kind,
        decimal Amount,
        string? Description = null)
    {
        public decimal SignedAmount => Kind switch
        {
            Plan4CurrentEntryKind.ProfitShare => Math.Abs(Amount),
            Plan4CurrentEntryKind.WorkCompensation => Math.Abs(Amount),
            Plan4CurrentEntryKind.InterestOnCapital => Math.Abs(Amount),
            Plan4CurrentEntryKind.LossShare => -Math.Abs(Amount),
            Plan4CurrentEntryKind.Drawings => -Math.Abs(Amount),
            Plan4CurrentEntryKind.GoodsDrawn => -Math.Abs(Amount),
            _ => Amount
        };

        /// <summary>مسحوبات بمعناها الواسع: نقدية أو عينية.</summary>
        public bool IsDrawings =>
            Kind == Plan4CurrentEntryKind.Drawings
            || Kind == Plan4CurrentEntryKind.GoodsDrawn;
    }

    /// <summary>
    /// أسهم شريك سارية من From إلى ToExclusive غير الشاملة
    /// (null = سارية حتى نهاية الفترة). شرائح الشريك الواحد لا
    /// تتداخل؛ التداخل خطأ بيانات يُرفض ولا يُجمع مضاعفًا.
    /// </summary>
    public sealed record Plan4ShareSlice(
        int PartnerId,
        decimal Shares,
        DateOnly From,
        DateOnly? ToExclusive = null);

    /// <summary>الحساب الذي يخصه سطر كشف الشريك.</summary>
    public enum Plan4PartnerAccount
    {
        Capital = 0,
        Current = 1
    }

    /// <summary>
    /// سطر كشف شريك داخل الفترة مع رصيدي رأس المال والجاري
    /// بعد السطر مباشرة، فيُتتبع كل رقم إلى حركته.
    /// </summary>
    public sealed record Plan4PartnerStatementLine(
        DateOnly Date,
        string SourceId,
        Plan4PartnerAccount Account,
        string KindCode,
        decimal SignedAmount,
        decimal CapitalBalanceAfter,
        decimal CurrentBalanceAfter,
        string? Description);

    /// <summary>
    /// كشف شريك عن فترة: رأس مال وجارٍ منفصلان لا يُخلطان.
    /// الإقفال = الافتتاحي + حركات الفترة، والمجاميع المصنفة
    /// تطابق الإقفال بالقرش. المسحوبات مقدار موجب معروض،
    /// وأثرها المدين داخل في إقفال الجاري.
    /// </summary>
    public sealed record Plan4PartnerStatement(
        int PartnerId,
        string Name,
        Plan4Period Period,
        decimal OpeningCapital,
        decimal CapitalContributed,
        decimal CapitalReturned,
        decimal ClosingCapital,
        decimal OpeningCurrent,
        decimal ProfitCredited,
        decimal LossDebited,
        decimal WorkCompensationCredited,
        decimal InterestOnCapitalCredited,
        decimal CashDrawings,
        decimal GoodsDrawn,
        decimal AdjustmentsNet,
        decimal ClosingCurrent,
        IReadOnlyList<Plan4PartnerStatementLine> Lines)
    {
        /// <summary>إجمالي مسحوبات الفترة نقدية وعينية (مقدار موجب).</summary>
        public decimal TotalDrawings => CashDrawings + GoodsDrawn;

        /// <summary>حقوق الشريك كلها: رأس مال + جارٍ (قد ينقصها مدين الجاري).</summary>
        public decimal TotalEquity => ClosingCapital + ClosingCurrent;

        /// <summary>الجاري مدين على الشريك عند الإقفال.</summary>
        public bool CurrentIsDebit => ClosingCurrent < 0m;

        /// <summary>المتاح للمسحوبات من الجاري الدائن وحده، بلا لمس رأس المال.</summary>
        public decimal AvailableForDrawings =>
            ClosingCurrent > 0m ? ClosingCurrent : 0m;
    }

    /// <summary>
    /// سياسة مسحوبات: حد شهري اختياري (نقدي وعيني معًا)، وهل
    /// يُسمح بتجاوز رصيد الجاري الدائن أو الحد الشهري. التجاوز
    /// المسموح يبقى تحذيرًا معلنًا، وغير المسموح خطأ يمنع.
    /// </summary>
    public sealed record Plan4DrawingsPolicy(
        decimal? MonthlyLimit = null,
        bool AllowCurrentOverdraw = false,
        bool AllowExceedMonthlyLimit = false);

    /// <summary>
    /// قرار فحص مسحوبات مقترحة قبل قيدها: الرصيد قبل وبعد،
    /// ومسحوبات الشهر قبل وبعد، وأخطاء مانعة وتحذيرات معلنة.
    /// </summary>
    public sealed record Plan4DrawingsDecision(
        bool IsAllowed,
        decimal CurrentBalanceBefore,
        decimal CurrentBalanceAfter,
        decimal DrawnInMonthBefore,
        decimal DrawnInMonthAfter,
        decimal? MonthlyLimitRemainingAfter,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings);

    /// <summary>أساس وزن توزيع الربح/الخسارة المرجح زمنيًا.</summary>
    public enum Plan4ProfitWeightBasis
    {
        /// <summary>رأس المال الفعلي × أيام بقائه (جنيه-يوم).</summary>
        CapitalTimeWeighted = 0,

        /// <summary>الأسهم السارية × أيام سريانها (سهم-يوم).</summary>
        ShareTimeWeighted = 1
    }

    /// <summary>وزن شريك داخل مقطع زمني ثابت الأساس.</summary>
    public sealed record Plan4SegmentWeight(
        int PartnerId, decimal BasisAmount, decimal Weight);

    /// <summary>
    /// مقطع من الفترة لا يتغير فيه أساس أي شريك (رأس مال أو
    /// أسهم)؛ حدود المقاطع هي تواريخ الحركات/تغير الأسهم،
    /// فالتوزيع قابل لإعادة الحساب يدويًا مقطعًا مقطعًا.
    /// </summary>
    public sealed record Plan4WeightSegment(
        DateOnly From,
        DateOnly ToInclusive,
        int Days,
        IReadOnlyList<Plan4SegmentWeight> Weights);

    /// <summary>
    /// نصيب شريك في توزيع: وزنه الزمني، ونسبته المعروضة
    /// (6 خانات، للعرض فقط)، ونصيبه الدقيق قبل تقريب القرش،
    /// والمبلغ المخصص بالقرش فعلًا.
    /// </summary>
    public sealed record Plan4DistributionLine(
        int PartnerId,
        string Name,
        decimal Weight,
        decimal WeightPercent,
        decimal AverageBasisAmount,
        decimal ExactAmount,
        decimal AllocatedAmount);

    /// <summary>
    /// نتيجة توزيع ربح (أو خسارة بإشارتها): مجموع المخصص يساوي
    /// المبلغ تمامًا بالقرش متى وُجد وزن موجب؛ وإن كان الوزن
    /// كله صفرًا بقي المبلغ غير موزّع معلنًا في Undistributed
    /// ولا يُخترع له أساس.
    /// </summary>
    public sealed record Plan4DistributionResult(
        decimal NetProfit,
        Plan4Period Period,
        Plan4ProfitWeightBasis Basis,
        IReadOnlyList<Plan4DistributionLine> Lines,
        IReadOnlyList<Plan4WeightSegment> Segments,
        decimal TotalWeight,
        decimal TotalAllocated,
        decimal Undistributed,
        IReadOnlyList<string> Warnings)
    {
        public bool IsFullyAllocated => Undistributed == 0m;
    }

    /// <summary>فائدة رأس مال شريك عن فترة على أساس جنيه-يوم.</summary>
    public sealed record Plan4InterestLine(
        int PartnerId,
        string Name,
        decimal CapitalDays,
        decimal AverageCapital,
        decimal ExactInterest,
        decimal InterestAmount);

    /// <summary>
    /// فائدة رأس مال كل شريك مقرّبة للقرش سطرًا سطرًا؛ المجموع
    /// مجموع الأسطر المقرّبة حتى يطابق قيود الجاري بالقرش.
    /// </summary>
    public sealed record Plan4InterestResult(
        Plan4Period Period,
        decimal AnnualRatePercent,
        IReadOnlyList<Plan4InterestLine> Lines,
        IReadOnlyList<Plan4WeightSegment> Segments,
        decimal TotalInterest);

    /// <summary>
    /// نصيب شريك في توزيع باعتمادات: مقابل عمل + فائدة رأس
    /// مال + نصيب الربح المتبقي. المجموع ما يُقيَّد دائنًا (أو
    /// مدينًا إن غلبت الخسارة المتبقية) في الجاري.
    /// </summary>
    public sealed record Plan4AppropriationLine(
        int PartnerId,
        string Name,
        decimal WorkCompensation,
        decimal InterestOnCapital,
        decimal ResidualProfitShare,
        decimal TotalCreditedToCurrent);

    /// <summary>
    /// توزيع باعتمادات: الربح قبل الاعتمادات، ومقابل العمل
    /// والفائدة، والربح المتبقي الموزّع مرجحًا زمنيًا بالقرش.
    /// تنبيه محاسبي: مقابل العمل والفائدة هنا اعتماد من الربح
    /// لا مصروف؛ إن كانا خُصما أصلًا للوصول إلى NetProfit فلا
    /// يُمرَّرا هنا ثانية حتى لا يُحسبا مرتين.
    /// </summary>
    public sealed record Plan4AppropriationResult(
        decimal NetProfitBeforeAppropriations,
        Plan4Period Period,
        Plan4ProfitWeightBasis ResidualBasis,
        decimal TotalWorkCompensation,
        decimal TotalInterestOnCapital,
        decimal ResidualProfit,
        IReadOnlyList<Plan4AppropriationLine> Lines,
        Plan4DistributionResult ResidualDistribution,
        IReadOnlyList<string> Warnings)
    {
        /// <summary>مجموع ما يُقيَّد في الجاري لكل الشركاء.</summary>
        public decimal TotalCreditedToCurrent
        {
            get
            {
                decimal total = 0m;
                foreach (var line in Lines)
                    total += line.TotalCreditedToCurrent;
                return total;
            }
        }
    }
}
