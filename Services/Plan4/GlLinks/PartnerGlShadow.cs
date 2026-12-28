using System.Globalization;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Partners;

namespace SimpleAccountingAppNew.Services.Plan4.GlLinks
{
    /// <summary>
    /// معالجة مقابل عمل الشريك وعائد رأس ماله: اعتماد من
    /// الربح (مدين 3106) أو مصروف تشغيلي (مدين 5109/5110).
    /// اختيار صريح في كل استدعاء بلا افتراض، لأن الخلط
    /// بينهما يضاعف الخصم إن كانا خُصما أصلًا للوصول
    /// إلى صافي الربح الموزّع.
    /// </summary>
    public enum PartnerGlAppropriationMode
    {
        AppropriationFromProfit,
        OperatingExpense
    }

    /// <summary>سطر كشف شريك من GL: مبلغ موقّع دائن موجب في حسابه.</summary>
    public sealed record PartnerGlStatementLine(
        DateOnly Date,
        string EntryId,
        Plan4PartnerAccount Account,
        string KindCode,
        decimal SignedAmount,
        decimal CapitalBalanceAfter,
        decimal CurrentBalanceAfter,
        string? Memo);

    /// <summary>
    /// قائمة شريك واحد من قيود GL المرحّلة عن فترة: رأس مال
    /// وجارٍ منفصلان ببُعد الشريك على الرقابيَّين 3104/3105،
    /// افتتاحي من قيود ما قبل الفترة وإقفال = افتتاحي +
    /// حركاتها. التصنيف (مساهمة/رد/ربح/خسارة/مسحوبات...)
    /// من رمز النوع في بيان سطر الجاري/رأس المال الذي
    /// يكتبه هذا الربط؛ سطر بلا رمز معروف يظهر «Other»
    /// معلنًا في المجاميع لا يُصنَّف تخمينًا.
    /// </summary>
    public sealed record PartnerGlStatement(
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
        decimal OtherNet,
        decimal ClosingCurrent,
        IReadOnlyList<PartnerGlStatementLine> Lines)
    {
        public decimal TotalDrawings => CashDrawings + GoodsDrawn;
        public decimal TotalEquity => ClosingCapital + ClosingCurrent;
        public bool CurrentIsDebit => ClosingCurrent < 0m;
    }

    /// <summary>
    /// خطة 4 — مهمة 74: الشركاء مربوطون بـ GL قيودًا ظلية
    /// وقوائم لكل شريك. رأس المال رقابي 3104 والجاري رقابي
    /// 3105 وبُعد الشريك إلزامي على كل سطر، فلا تختلط
    /// أرصدة الشركاء ولا تُخصم المسحوبات من رأس المال.
    /// التوزيع والاعتمادات من نتائج
    /// <see cref="Plan4TimeWeightedDistribution"/> كما
    /// حُسبت بالقرش؛ غير الموزّع المعلن يوقف القيد حتى
    /// لا يرحّل توزيع ناقص صامتًا. لا تفعيل رسمي ولا
    /// بيانات حقيقية: مسودات ظلية للمقارنة مع دفتر
    /// الشركاء النقي ومطابقته سطرًا بسطر في الإقفال.
    /// </summary>
    public static class PartnerGlShadow
    {
        /// <summary>مرجع بُعد الشريك في GL: رقمه كما هو.</summary>
        public static string PartnerRefOf(int partnerId)
        {
            if (partnerId <= 0)
                throw new ArgumentException(
                    "رقم الشريك يجب أن يكون أكبر من صفر.",
                    nameof(partnerId));
            return partnerId.ToString(CultureInfo.InvariantCulture);
        }

        private static GlDimensions Dims(int partnerId) =>
            new(PartnerRef: PartnerRefOf(partnerId));

        private static void RequirePartnerAccounts(GlChartOfAccounts chart)
        {
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.PartnerCapital,
                GlSubledgerModule.Partners);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.PartnerCurrent,
                GlSubledgerModule.Partners);
            GlLinkCommon.RequireAccount(
                chart, GlLinkAccounts.PartnerAppropriations, null);
        }

        /// <summary>
        /// حركة رأس مال واحدة من دفتر الشركاء: مساهمة مدين
        /// نقد ودائن رقابي رأس المال، وردّ رأس مال عكسها.
        /// مرجع المستند هو معرف الحركة نفسه فلا تُرحَّل
        /// مرتين بمفتاح عدم تكرار الحفظ.
        /// </summary>
        public static GlJournalEntry CapitalMovementEntry(
            GlChartOfAccounts chart, string entryId,
            Plan4CapitalMovement movement, ShadowCashChannel channel)
        {
            if (movement is null)
                throw new ArgumentNullException(nameof(movement));
            RequirePartnerAccounts(chart);
            GlLinkCommon.RequirePositivePenny(
                movement.Amount, "مبلغ حركة رأس المال");
            var cash = GlLinkCommon.CashAccount(channel);
            GlLinkCommon.RequireAccount(chart, cash, null);
            var dims = Dims(movement.PartnerId);
            var contribution = movement.Kind
                == Plan4CapitalMovementKind.Contribution;
            var kindCode = movement.Kind.ToString();
            var lines = contribution
                ? new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(cash, movement.Amount, dims, kindCode),
                    GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCapital, movement.Amount,
                        dims, kindCode)
                }
                : new List<GlJournalLine>
                {
                    GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerCapital, movement.Amount,
                        dims, kindCode),
                    GlJournalLine.CreditLine(cash, movement.Amount, dims, kindCode)
                };
            return GlLinkCommon.FinishSubledger(
                chart, entryId, movement.Date,
                $"ظلي: {(contribution ? "مساهمة رأس مال" : "رد رأس مال")} "
                + $"شريك {movement.PartnerId}",
                GlSubledgerModule.Partners, movement.Id, lines);
        }

        /// <summary>
        /// قيد جارٍ واحد من دفتر الشركاء:
        /// ربح مدين اعتمادات 3106 ودائن جارٍ، وخسارة عكسها،
        /// ومقابل عمل/عائد رأس مال بحسب المعالجة المختارة
        /// صراحة، ومسحوبات نقدية مدين جارٍ ودائن نقد،
        /// ومسحوبات عينية وتسوية مقابل حساب مصرّح صراحة
        /// (غير رقابي؛ مخزون رقابي يحتاج قيد دفتره فلا
        /// يُرحَّل هنا). رمز النوع في بيان سطر الجاري حتى
        /// تُصنَّف قائمة الشريك من GL وحده.
        /// </summary>
        public static GlJournalEntry CurrentEntry(
            GlChartOfAccounts chart, string entryId,
            Plan4CurrentEntry entry, PartnerGlAppropriationMode mode,
            ShadowCashChannel channel = ShadowCashChannel.Cash,
            string? counterAccountCode = null,
            GlDimensions? counterDimensions = null)
        {
            if (entry is null)
                throw new ArgumentNullException(nameof(entry));
            RequirePartnerAccounts(chart);
            var dims = Dims(entry.PartnerId);
            var kindCode = entry.Kind.ToString();
            var lines = new List<GlJournalLine>();

            void CreditCurrent(decimal amount) => lines.Add(
                GlJournalLine.CreditLine(
                    GlLinkAccounts.PartnerCurrent, amount, dims, kindCode));
            void DebitCurrent(decimal amount) => lines.Add(
                GlJournalLine.DebitLine(
                    GlLinkAccounts.PartnerCurrent, amount, dims, kindCode));
            string Counter()
            {
                var code = GlLinkCommon.RequireText(
                    counterAccountCode,
                    $"الحساب المقابل لقيد {kindCode}");
                GlLinkCommon.RequireAccount(chart, code, null);
                return code;
            }
            // أبعاد الحساب المقابل كما يمررها المستدعي
            // (مركز تكلفة/مشروع...) زائد بُعد الشريك، حتى
            // لا يسقط قيد صحيح لنقص بُعد مقابل.
            var source = counterDimensions ?? GlDimensions.Empty;
            var counterDims = new GlDimensions(
                ProjectRef: source.ProjectRef,
                ClientRef: source.ClientRef,
                SupplierRef: source.SupplierRef,
                EmployeeRef: source.EmployeeRef,
                CostCenterRef: source.CostCenterRef,
                ContractRef: source.ContractRef,
                PartnerRef: PartnerRefOf(entry.PartnerId),
                AssociationRef: source.AssociationRef,
                FundRef: source.FundRef);
            string Cash()
            {
                var code = GlLinkCommon.CashAccount(channel);
                GlLinkCommon.RequireAccount(chart, code, null);
                return code;
            }

            switch (entry.Kind)
            {
                case Plan4CurrentEntryKind.ProfitShare:
                    GlLinkCommon.RequirePositivePenny(
                        entry.Amount, "نصيب الربح");
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerAppropriations,
                        entry.Amount, dims, kindCode));
                    CreditCurrent(entry.Amount);
                    break;
                case Plan4CurrentEntryKind.LossShare:
                    GlLinkCommon.RequirePositivePenny(
                        entry.Amount, "نصيب الخسارة");
                    DebitCurrent(entry.Amount);
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerAppropriations,
                        entry.Amount, dims, kindCode));
                    break;
                case Plan4CurrentEntryKind.WorkCompensation:
                case Plan4CurrentEntryKind.InterestOnCapital:
                    GlLinkCommon.RequirePositivePenny(
                        entry.Amount, "مبلغ الاعتماد");
                    var debitCode = mode
                        == PartnerGlAppropriationMode.OperatingExpense
                        ? entry.Kind
                            == Plan4CurrentEntryKind.WorkCompensation
                            ? GlLinkAccounts.PartnerWorkCompensation
                            : GlLinkAccounts.PartnerCapitalReturn
                        : GlLinkAccounts.PartnerAppropriations;
                    GlLinkCommon.RequireAccount(chart, debitCode, null);
                    lines.Add(GlJournalLine.DebitLine(
                        debitCode, entry.Amount, dims, kindCode));
                    CreditCurrent(entry.Amount);
                    break;
                case Plan4CurrentEntryKind.Drawings:
                    GlLinkCommon.RequirePositivePenny(
                        entry.Amount, "المسحوبات النقدية");
                    DebitCurrent(entry.Amount);
                    lines.Add(GlJournalLine.CreditLine(
                        Cash(), entry.Amount, dims, kindCode));
                    break;
                case Plan4CurrentEntryKind.GoodsDrawn:
                    GlLinkCommon.RequirePositivePenny(
                        entry.Amount, "قيمة المسحوبات العينية");
                    DebitCurrent(entry.Amount);
                    lines.Add(GlJournalLine.CreditLine(
                        Counter(), entry.Amount, counterDims, kindCode));
                    break;
                case Plan4CurrentEntryKind.Adjustment:
                    GlLinkCommon.RequirePenny(entry.Amount, "التسوية");
                    if (entry.Amount == 0m)
                        throw new ArgumentException(
                            "تسوية جارٍ صفرية لا قيد لها.");
                    var counter = Counter();
                    if (entry.Amount > 0m)
                    {
                        lines.Add(GlJournalLine.DebitLine(
                            counter, entry.Amount, counterDims, kindCode));
                        CreditCurrent(entry.Amount);
                    }
                    else
                    {
                        DebitCurrent(-entry.Amount);
                        lines.Add(GlJournalLine.CreditLine(
                            counter, -entry.Amount, counterDims, kindCode));
                    }
                    break;
                default:
                    throw new ArgumentException(
                        $"نوع قيد جارٍ غير معروف: {entry.Kind}.");
            }

            return GlLinkCommon.FinishSubledger(
                chart, entryId, entry.Date,
                $"ظلي: قيد جارٍ {kindCode} شريك {entry.PartnerId}",
                GlSubledgerModule.Partners, entry.Id, lines);
        }

        /// <summary>
        /// قيد توزيع ربح/خسارة مرجح زمنيًا كامل: ربح مدين
        /// اعتمادات بمجموع المخصص ودائن جارٍ كل شريك
        /// بنصيبه، وخسارة عكسها بأسطر مدينة. توزيع فيه
        /// غير موزّع معلن أو مجموع مخصصه لا يساوي صافي
        /// الربح مرفوض؛ لا ترحيل ناقص صامت.
        /// </summary>
        public static GlJournalEntry DistributionEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef, Plan4DistributionResult result)
        {
            if (result is null)
                throw new ArgumentNullException(nameof(result));
            RequirePartnerAccounts(chart);
            if (result.Undistributed != 0m)
                throw new ArgumentException(
                    $"التوزيع فيه غير موزّع معلن {result.Undistributed:0.00}؛ "
                    + "لا قيد ظلي لتوزيع ناقص حتى يُحسم أساسه.");
            var allocated = result.Lines.Sum(l => l.AllocatedAmount);
            if (allocated != result.NetProfit
                || result.TotalAllocated != result.NetProfit)
                throw new ArgumentException(
                    "مجموع المخصص لا يساوي صافي الربح الموزّع؛ "
                    + "القيد الظلي لا يصلح توزيعًا مختلًا.");
            if (result.NetProfit == 0m)
                throw new ArgumentException(
                    "صافي الربح الموزّع صفر؛ لا قيد توزيع صفري.");

            var profit = result.NetProfit > 0m;
            var kindCode = profit ? "ProfitShare" : "LossShare";
            var lines = new List<GlJournalLine>();
            foreach (var line in result.Lines)
            {
                GlLinkCommon.RequirePenny(
                    line.AllocatedAmount,
                    $"نصيب الشريك {line.PartnerId}");
                if (line.AllocatedAmount == 0m) continue;
                if (profit != line.AllocatedAmount > 0m)
                    throw new ArgumentException(
                        $"نصيب الشريك {line.PartnerId} إشارته عكس "
                        + "إشارة صافي الربح الموزّع.");
                // سطر اعتمادات لكل شريك ببُعده، لا سطر مجمّع
                // بلا شريك: 3106 بُعد الشريك إلزامي عليه.
                var dims = Dims(line.PartnerId);
                if (profit)
                {
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerAppropriations,
                        line.AllocatedAmount, dims, kindCode));
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCurrent,
                        line.AllocatedAmount, dims, kindCode));
                }
                else
                {
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerCurrent,
                        -line.AllocatedAmount, dims, kindCode));
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerAppropriations,
                        -line.AllocatedAmount, dims, kindCode));
                }
            }
            if (lines.Count == 0)
                throw new ArgumentException(
                    "التوزيع بلا أنصبة غير صفرية؛ لا قيد له.");

            return GlLinkCommon.FinishSubledger(
                chart, entryId, date,
                $"ظلي: توزيع {(profit ? "ربح" : "خسارة")} شركاء "
                + $"{result.Period.From:yyyy-MM-dd}.."
                + $"{result.Period.ToInclusive:yyyy-MM-dd}",
                GlSubledgerModule.Partners, sourceDocumentRef, lines);
        }

        /// <summary>
        /// قيد توزيع باعتمادات: مقابل عمل وعائد رأس مال
        /// بحسب المعالجة المختارة صراحة، والربح المتبقي
        /// (أو خسارته) على اعتمادات 3106، وكل مكوّن سطر
        /// جارٍ مستقل برمز نوعه حتى تطابق قائمة الشريك
        /// دفتر الشركاء مكوّنًا مكوّنًا. مجموع الاعتمادات
        /// المدينة على 3106 في وضع الاعتماد يساوي صافي
        /// الربح قبل الاعتمادات متى كان المتبقي موجبًا؛
        /// وفي وضع المصروف يبقى على 3106 المتبقي وحده.
        /// </summary>
        public static GlJournalEntry AppropriationEntry(
            GlChartOfAccounts chart, string entryId, DateOnly date,
            string sourceDocumentRef,
            Plan4AppropriationResult result,
            PartnerGlAppropriationMode mode)
        {
            if (result is null)
                throw new ArgumentNullException(nameof(result));
            RequirePartnerAccounts(chart);
            if (result.ResidualDistribution.Undistributed != 0m)
                throw new ArgumentException(
                    "الربح المتبقي فيه غير موزّع معلن؛ لا قيد ظلي ناقص.");
            var workTotal = result.Lines.Sum(l => l.WorkCompensation);
            var interestTotal =
                result.Lines.Sum(l => l.InterestOnCapital);
            var residualTotal =
                result.Lines.Sum(l => l.ResidualProfitShare);
            if (workTotal != result.TotalWorkCompensation
                || interestTotal != result.TotalInterestOnCapital
                || residualTotal != result.ResidualProfit)
                throw new ArgumentException(
                    "مجاميع مكوّنات التوزيع لا تطابق أسطر الشركاء؛ "
                    + "القيد الظلي لا يصلح توزيعًا مختلًا.");
            if (result.NetProfitBeforeAppropriations
                != workTotal + interestTotal + residualTotal)
                throw new ArgumentException(
                    "صافي الربح قبل الاعتمادات لا يساوي مقابل العمل "
                    + "زائد العائد زائد المتبقي؛ توزيع مختل مرفوض.");

            var expenseMode = mode
                == PartnerGlAppropriationMode.OperatingExpense;
            if (expenseMode)
            {
                GlLinkCommon.RequireAccount(
                    chart, GlLinkAccounts.PartnerWorkCompensation, null);
                GlLinkCommon.RequireAccount(
                    chart, GlLinkAccounts.PartnerCapitalReturn, null);
            }

            var lines = new List<GlJournalLine>();
            foreach (var line in result.Lines)
            {
                var dims = Dims(line.PartnerId);
                void Component(
                    decimal amount, string kindCode, string debitCode)
                {
                    GlLinkCommon.RequireNonNegativePenny(
                        amount, $"{kindCode} الشريك {line.PartnerId}");
                    if (amount == 0m) return;
                    lines.Add(GlJournalLine.DebitLine(
                        debitCode, amount, dims, kindCode));
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCurrent, amount,
                        dims, kindCode));
                }
                Component(line.WorkCompensation, "WorkCompensation",
                    expenseMode
                        ? GlLinkAccounts.PartnerWorkCompensation
                        : GlLinkAccounts.PartnerAppropriations);
                Component(line.InterestOnCapital, "InterestOnCapital",
                    expenseMode
                        ? GlLinkAccounts.PartnerCapitalReturn
                        : GlLinkAccounts.PartnerAppropriations);

                GlLinkCommon.RequirePenny(
                    line.ResidualProfitShare,
                    $"المتبقي للشريك {line.PartnerId}");
                if (line.ResidualProfitShare > 0m)
                {
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerAppropriations,
                        line.ResidualProfitShare, dims, "ProfitShare"));
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerCurrent,
                        line.ResidualProfitShare, dims, "ProfitShare"));
                }
                else if (line.ResidualProfitShare < 0m)
                {
                    lines.Add(GlJournalLine.DebitLine(
                        GlLinkAccounts.PartnerCurrent,
                        -line.ResidualProfitShare, dims, "LossShare"));
                    lines.Add(GlJournalLine.CreditLine(
                        GlLinkAccounts.PartnerAppropriations,
                        -line.ResidualProfitShare, dims, "LossShare"));
                }
            }
            if (lines.Count < 2)
                throw new ArgumentException(
                    "التوزيع باعتمادات كله أصفار؛ لا قيد صفري.");

            return GlLinkCommon.FinishSubledger(
                chart, entryId, date,
                "ظلي: توزيع شركاء باعتمادات "
                + $"{result.Period.From:yyyy-MM-dd}.."
                + $"{result.Period.ToInclusive:yyyy-MM-dd}",
                GlSubledgerModule.Partners, sourceDocumentRef, lines);
        }

        /// <summary>
        /// قوائم كل شريك من قيود GL المرحّلة وحدها عن فترة،
        /// مرتبة برقم الشريك. قيود ما قبل الفترة افتتاحي،
        /// وما بعدها خارج القائمة، والمسودات خارجة. سطر
        /// رقابي شركاء ببُعد شريك غير رقمي أو لشريك غير
        /// ممرر يُرفض صراحة حتى لا تسقط حركة من القوائم.
        /// </summary>
        public static IReadOnlyList<PartnerGlStatement> BuildStatements(
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            IEnumerable<GlJournalEntry>? entries)
        {
            if (period is null)
                throw new ArgumentNullException(nameof(period));
            if (period.Days <= 0)
                throw new ArgumentException(
                    "فترة قائمة الشريك مقلوبة أو فارغة.", nameof(period));
            if (partners is null || partners.Count == 0)
                throw new ArgumentException(
                    "لا شركاء لبناء قوائمهم.", nameof(partners));
            foreach (var group in partners
                         .GroupBy(p => p.PartnerId)
                         .Where(g => g.Count() > 1))
                throw new ArgumentException(
                    $"رقم شريك مكرر في القوائم: {group.Key}.");

            var known = partners.Select(p => p.PartnerId).ToHashSet();
            var counted = GlLinkCommon.Counted(entries).ToList();

            // كل سطر على رقابيَّي الشركاء يجب أن يخص شريكًا
            // ممررًا ببُعد رقمي، وإلا سقطت حركة من القوائم.
            foreach (var entry in counted)
            foreach (var line in entry.Lines)
            {
                if (line.AccountCode is not
                    (GlLinkAccounts.PartnerCapital
                     or GlLinkAccounts.PartnerCurrent))
                    continue;
                var partnerRef =
                    line.EffectiveDimensions.PartnerRef?.Trim();
                if (!int.TryParse(partnerRef, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var partnerId)
                    || !known.Contains(partnerId))
                    throw new ArgumentException(
                        $"سطر القيد {entry.Id} على حساب شركاء رقابي "
                        + $"ببُعد شريك «{partnerRef}» غير معروف في "
                        + "القوائم؛ لا حركة تسقط صامتًا.");
            }

            var statements = new List<PartnerGlStatement>();
            foreach (var partner in partners.OrderBy(p => p.PartnerId))
            {
                var partnerRef = PartnerRefOf(partner.PartnerId);
                var own = new List<(
                    DateOnly Date, string EntryId, int Order,
                    Plan4PartnerAccount Account, string KindCode,
                    decimal Signed, string? Memo)>();
                var order = 0;
                foreach (var entry in counted)
                foreach (var line in entry.Lines)
                {
                    var account = line.AccountCode switch
                    {
                        GlLinkAccounts.PartnerCapital =>
                            Plan4PartnerAccount.Capital,
                        GlLinkAccounts.PartnerCurrent =>
                            Plan4PartnerAccount.Current,
                        _ => (Plan4PartnerAccount?)null
                    };
                    if (account is null) continue;
                    if (!string.Equals(
                            line.EffectiveDimensions.PartnerRef?.Trim(),
                            partnerRef, StringComparison.Ordinal))
                        continue;
                    own.Add((entry.Date, entry.Id, order++,
                        account.Value,
                        string.IsNullOrWhiteSpace(line.Memo)
                            ? "Other" : line.Memo.Trim(),
                        line.Credit - line.Debit, line.Memo));
                }

                var openingCapital = own
                    .Where(l => l.Date < period.From
                        && l.Account == Plan4PartnerAccount.Capital)
                    .Sum(l => l.Signed);
                var openingCurrent = own
                    .Where(l => l.Date < period.From
                        && l.Account == Plan4PartnerAccount.Current)
                    .Sum(l => l.Signed);

                var capital = openingCapital;
                var current = openingCurrent;
                var lines = new List<PartnerGlStatementLine>();
                foreach (var item in own
                    .Where(l => period.Contains(l.Date))
                    .OrderBy(l => l.Date)
                    .ThenBy(l => l.Account)
                    .ThenBy(l => l.Order))
                {
                    if (item.Account == Plan4PartnerAccount.Capital)
                        capital += item.Signed;
                    else
                        current += item.Signed;
                    lines.Add(new PartnerGlStatementLine(
                        item.Date, item.EntryId, item.Account,
                        item.KindCode, item.Signed,
                        capital, current, item.Memo));
                }

                decimal SumKind(string kind, bool creditPositive) =>
                    lines.Where(l => l.KindCode == kind)
                        .Sum(l => creditPositive ? l.SignedAmount
                            : -l.SignedAmount);
                var classified = new[]
                {
                    "Contribution", "ReturnOfCapital", "ProfitShare",
                    "LossShare", "WorkCompensation",
                    "InterestOnCapital", "Drawings", "GoodsDrawn",
                    "Adjustment"
                };
                statements.Add(new PartnerGlStatement(
                    partner.PartnerId, partner.Name, period,
                    openingCapital,
                    SumKind("Contribution", true),
                    SumKind("ReturnOfCapital", false),
                    capital,
                    openingCurrent,
                    SumKind("ProfitShare", true),
                    SumKind("LossShare", false),
                    SumKind("WorkCompensation", true),
                    SumKind("InterestOnCapital", true),
                    SumKind("Drawings", false),
                    SumKind("GoodsDrawn", false),
                    SumKind("Adjustment", true),
                    lines.Where(l =>
                            l.Account == Plan4PartnerAccount.Current
                            && !classified.Contains(l.KindCode))
                        .Sum(l => l.SignedAmount)
                    + lines.Where(l =>
                            l.Account == Plan4PartnerAccount.Capital
                            && l.KindCode is not
                                ("Contribution" or "ReturnOfCapital"))
                        .Sum(l => l.SignedAmount),
                    current,
                    lines));
            }
            return statements;
        }

        /// <summary>
        /// مطابقة قائمة GL لشريك مع كشف دفتر الشركاء النقي
        /// عن الفترة نفسها: افتتاحي وإقفال ومجاميع مصنفة
        /// بالقرش. فروق معلنة بنصها، وفارغة تعني مطابقة
        /// كاملة. رأس مال GL غير المصنف (Other) يظهر في
        /// OtherNet ولا يدخل مجاميع رأس المال
        /// المصنفة، فينكشف فرقه هنا إن وُجد.
        /// </summary>
        public static IReadOnlyList<string> Reconcile(
            PartnerGlStatement gl, Plan4PartnerStatement ledger)
        {
            if (gl is null) throw new ArgumentNullException(nameof(gl));
            if (ledger is null)
                throw new ArgumentNullException(nameof(ledger));
            var differences = new List<string>();
            void Compare(string label, decimal glValue, decimal ledgerValue)
            {
                if (glValue != ledgerValue)
                    differences.Add(
                        $"{label} الشريك {gl.PartnerId}: GL "
                        + $"{glValue:0.00} مقابل دفتر الشركاء "
                        + $"{ledgerValue:0.00} "
                        + $"(فرق {glValue - ledgerValue:0.00}).");
            }
            if (gl.PartnerId != ledger.PartnerId)
                differences.Add(
                    $"قائمة GL للشريك {gl.PartnerId} وكشف الدفتر "
                    + $"للشريك {ledger.PartnerId}؛ لا مطابقة بين شريكين.");
            if (gl.Period != ledger.Period)
                differences.Add(
                    "فترتا قائمة GL وكشف دفتر الشركاء مختلفتان؛ "
                    + "المطابقة عن الفترة نفسها فقط.");
            Compare("افتتاحي رأس المال",
                gl.OpeningCapital, ledger.OpeningCapital);
            Compare("مساهمات رأس المال",
                gl.CapitalContributed, ledger.CapitalContributed);
            Compare("رد رأس المال",
                gl.CapitalReturned, ledger.CapitalReturned);
            Compare("إقفال رأس المال",
                gl.ClosingCapital, ledger.ClosingCapital);
            Compare("افتتاحي الجاري",
                gl.OpeningCurrent, ledger.OpeningCurrent);
            Compare("نصيب الربح",
                gl.ProfitCredited, ledger.ProfitCredited);
            Compare("نصيب الخسارة",
                gl.LossDebited, ledger.LossDebited);
            Compare("مقابل العمل",
                gl.WorkCompensationCredited,
                ledger.WorkCompensationCredited);
            Compare("عائد رأس المال",
                gl.InterestOnCapitalCredited,
                ledger.InterestOnCapitalCredited);
            Compare("المسحوبات النقدية",
                gl.CashDrawings, ledger.CashDrawings);
            Compare("المسحوبات العينية",
                gl.GoodsDrawn, ledger.GoodsDrawn);
            Compare("التسويات",
                gl.AdjustmentsNet, ledger.AdjustmentsNet);
            Compare("إقفال الجاري",
                gl.ClosingCurrent, ledger.ClosingCurrent);
            if (gl.OtherNet != 0m)
                differences.Add(
                    $"حركات شركاء GL غير مصنفة للشريك {gl.PartnerId} "
                    + $"بصافي {gl.OtherNet:0.00} لا مقابل لها "
                    + "في دفتر الشركاء.");
            return differences;
        }
    }
}
