using System.Globalization;
using System.Text;
using SimpleAccountingAppNew.Models.OwnersUnion;

namespace SimpleAccountingAppNew.Services.OwnersUnion
{
    /// <summary>خطأ اتحاد ملاك برسالة عربية جاهزة للعرض.</summary>
    public sealed class OwnersUnionException : InvalidOperationException
    {
        public OwnersUnionException(string message) : base(message) { }
    }

    /// <summary>نصيب وحدة محسوب قبل الحفظ (وزن ومبلغ).</summary>
    public sealed record OwnersShare(int UnitId, string UnitCode,
        decimal Weight, decimal AreaSqm, decimal Amount);

    /// <summary>سطر بيان وحدة لفترة: مطالب ومسدد وباقٍ ومتأخر.</summary>
    public sealed record OwnersStatementRow(
        int UnitId, string UnitCode, string? OwnerName,
        decimal AreaSqm, decimal Coefficient,
        decimal ChargedInPeriod, decimal PaidInPeriod,
        decimal TotalCharged, decimal TotalPaid, decimal Balance,
        decimal OverdueAmount, int OverdueCount);

    /// <summary>
    /// بيان اتحاد لفترة جاهز للعرض والطباعة: مطالب/مسدد الفترة
    /// لكل وحدة، ومصروفات الاتحاد في الفترة وسطورها، ورصيد
    /// صندوقه الكلي (كل المحصّل المسجل − كل المصروفات
    /// المسجلة) والمتأخر — أرقام مشتقة من سجلات صريحة فقط.
    /// </summary>
    public sealed record OwnersStatement(
        string AssociationName, DateTime From, DateTime To,
        IReadOnlyList<OwnersStatementRow> Rows,
        decimal ChargedInPeriod, decimal PaidInPeriod,
        decimal TotalBalance, decimal TotalOverdue,
        decimal ExpensesInPeriod, decimal TotalExpenses,
        decimal TotalCollected, decimal FundBalance,
        IReadOnlyList<OwnersExpense> PeriodExpenses);

    /// <summary>
    /// تنبيه استحقاق واحد: متبقي وحدة على مطالبة متأخرة أو
    /// قريبة الاستحقاق. مشتق حي من الأسطر والسدادات — يختفي
    /// وحده عند السداد، فلا جدول تنبيهات ولا تكرار.
    /// </summary>
    public sealed record OwnersDueAlert(
        int AssociationId, string AssociationName,
        int ChargeId, string ChargeTitle, string? PeriodLabel,
        DateTime DueDate, int UnitId, string UnitCode,
        string? OwnerName, decimal Remaining,
        bool IsOverdue, int DaysOverdue, int DaysUntilDue)
    {
        /// <summary>حالة التنبيه كما تُعرض في الشاشة.</summary>
        public string StatusText => IsOverdue
            ? $"متأخر منذ {DaysOverdue} يوم"
            : DaysUntilDue == 0
                ? "يستحق اليوم"
                : $"يستحق بعد {DaysUntilDue} يوم";
    }

    /// <summary>
    /// موقف وحدة واحدة الكلي: مطالبها ومسددها ومتبقيها
    /// ومتأخرها وأقرب استحقاق قادم عليها بمبلغه.
    /// </summary>
    public sealed record OwnersUnitBalance(
        int UnitId, string UnitCode, string? OwnerName,
        decimal AreaSqm, decimal Coefficient, string Status,
        decimal TotalCharged, decimal TotalPaid, decimal Remaining,
        decimal OverdueAmount, int OverdueCount,
        DateTime? NextDueDate, decimal NextDueAmount);

    /// <summary>سطر مطالبة واحد في كشف وحدة مفصّل.</summary>
    public sealed record OwnersUnitStatementLine(
        int ChargeId, string ChargeTitle, string? PeriodLabel,
        DateTime DueDate, decimal Amount, decimal Paid,
        decimal Remaining, string Status, bool IsCancelled);

    /// <summary>
    /// سداد واحد في كشف وحدة مفصّل. المعكوس يبقى ظاهرًا
    /// بسببه ولا يدخل أي مجموع (EffectiveAmount صفر).
    /// </summary>
    public sealed record OwnersUnitStatementPayment(
        int PaymentId, string ChargeTitle, DateTime PaidAt,
        decimal Amount, string? Method, string? Reference,
        bool IsReversed, string? ReversalReason,
        bool OnCancelledCharge = false);

    /// <summary>
    /// كشف وحدة واحدة مفصّل: موقفها الكلي (نفس أرقام
    /// BuildUnitBalances حرفيًا) وسطور مطالباتها وسداداتها
    /// سطرًا سطرًا من جداول الاتحاد القائمة — لا مصدر ثانٍ.
    /// المطالبات الملغاة تظهر موسومة خارج المجاميع،
    /// والسدادات المعكوسة تظهر موسومة خارج المسدد.
    /// </summary>
    public sealed record OwnersUnitStatement(
        int AssociationId, string AssociationName,
        OwnersUnitBalance Balance, DateTime AsOf,
        IReadOnlyList<OwnersUnitStatementLine> Lines,
        IReadOnlyList<OwnersUnitStatementPayment> Payments);

    /// <summary>
    /// ملخص اتحاد لإدارة مستمرة: مطالب/محصّل/متبقٍ/متأخر،
    /// مصروفات ورصيد صندوق، وعدد الوحدات المشاركة. كل رقم
    /// من سجل مسجل — الصندوق قد يسلب إن صرف الاتحاد قبل
    /// التحصيل، ويُعرض كما هو بلا تجميل.
    /// </summary>
    public sealed record OwnersAssociationSummary(
        int AssociationId, string AssociationName,
        int UnitsCount, int ParticipatingUnitsCount,
        decimal TotalCharged, decimal TotalCollected,
        decimal TotalRemaining, decimal TotalOverdue,
        int OverdueLinesCount, decimal TotalExpenses,
        decimal FundBalance);

    /// <summary>
    /// قاعدة حالة وحدة واحدة كما اعتمدها المكتب: عنوان خانة
    /// الاسم وعنوان خانة السعر في الشاشة، وهل الاسم/السعر
    /// مطلوب أو اختياري أو ممنوع، وافتراضي المشاركة في
    /// المطالبات لوحدة جديدة. مصدر واحد تقرأه الشاشة للعناوين
    /// والافتراضي وتطبّقه الخدمة تحققًا قبل أي حفظ — فلا
    /// تنحرف الشاشة عن الخدمة ولا يُحفظ تناقض من أي طريق آخر.
    /// </summary>
    public sealed record OwnersUnitStatusRule(
        string Status, string NameLabel, string PriceLabel,
        bool NameRequired, bool NameAllowed,
        bool PriceRequired, bool PriceAllowed,
        bool DefaultParticipatesInCharges);

    /// <summary>
    /// منطق اتحاد الملاك النقي: توزيع مطالبة بأساس مساحة×معامل أو
    /// ثابت لكل وحدة، وبناء بيان فترة. بلا قاعدة بيانات ولا واجهة —
    /// قابل للاختبار وحده، والخدمة تطبّقه وتحفظ لقطاته.
    ///
    /// قاعدة التقريب: كل نصيب يُقرَّب لقرشين (AwayFromZero)، وفرق
    /// التقريب كله يذهب لأكبر وزن (وعند التساوي أول وحدة بترتيب
    /// الكود) حتى يساوي مجموع الأسطر إجمالي المطالبة تمامًا —
    /// لا قرش يضيع ولا يزيد صامتًا.
    /// </summary>
    public static class OwnersUnionLogic
    {
        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        // ---------- اتساق حالة الوحدة (المعتمد) ----------
        /// <summary>
        /// قاعدة الحالة: متاحة للبيع بلا اسم وسعر عرض اختياري،
        /// محجوزة بحاجز مطلوب وسعر متفق عليه اختياري، مباعة
        /// بمشترٍ وسعر بيع مطلوبين، ملك قائم بمالك مطلوب وبلا
        /// سعر. افتراضي المشاركة في المطالبات: المتاحة لا
        /// تشارك، وغيرها يشارك — افتراضي لوحدة جديدة فقط،
        /// والمشاركة نفسها اختيار صريح لا تقلبه الحالة.
        /// </summary>
        public static OwnersUnitStatusRule RuleForUnitStatus(
            string status) => status switch
            {
                OwnersUnionConstants.UnitAvailable => new(
                    status, "الاسم (بدون اسم — متاحة للبيع)",
                    "سعر العرض (اختياري)",
                    NameRequired: false, NameAllowed: false,
                    PriceRequired: false, PriceAllowed: true,
                    DefaultParticipatesInCharges: false),
                OwnersUnionConstants.UnitReserved => new(
                    status, "اسم الحاجز *",
                    "السعر المتفق عليه (اختياري)",
                    NameRequired: true, NameAllowed: true,
                    PriceRequired: false, PriceAllowed: true,
                    DefaultParticipatesInCharges: true),
                OwnersUnionConstants.UnitSold => new(
                    status, "اسم المشتري *", "سعر البيع *",
                    NameRequired: true, NameAllowed: true,
                    PriceRequired: true, PriceAllowed: true,
                    DefaultParticipatesInCharges: true),
                OwnersUnionConstants.UnitOwned => new(
                    status, "اسم المالك *",
                    "السعر (بدون سعر — ملك قائم)",
                    NameRequired: true, NameAllowed: true,
                    PriceRequired: false, PriceAllowed: false,
                    DefaultParticipatesInCharges: true),
                _ => throw new OwnersUnionException(
                    $"حالة وحدة غير معروفة: {status}.")
            };

        /// <summary>
        /// تحقق اتساق حالة الوحدة برسائل عربية واضحة، ويطبّقه
        /// حفظ الخدمة قبل الكتابة فلا يكفي تحقق الشاشة. الاسم
        /// يُقصّ ويُصفَّر إن كان فراغًا. المشاركة في المطالبات
        /// لا تُمس هنا أبدًا: اختيار صريح من المستخدم، وتغيير
        /// الحالة وحده لا يقلب مشاركة وحدة قائمة.
        /// </summary>
        public static void ValidateUnitStatus(OwnersUnit unit)
        {
            var rule = RuleForUnitStatus(unit.Status);
            unit.OwnerName = string.IsNullOrWhiteSpace(unit.OwnerName)
                ? null : unit.OwnerName.Trim();

            if (!rule.NameAllowed && unit.OwnerName != null)
                throw new OwnersUnionException(
                    "الوحدة المتاحة للبيع تُحفظ بدون اسم — احذف الاسم، " +
                    "أو غيّر الحالة إلى «محجوزة» أو «مباعة» أو " +
                    "«ملك قائم» إن كان للوحدة صاحب فعلًا.");
            if (rule.NameRequired && unit.OwnerName == null)
                throw new OwnersUnionException(unit.Status switch
                {
                    OwnersUnionConstants.UnitReserved =>
                        "اسم الحاجز مطلوب للوحدة المحجوزة — " +
                        "اكتب اسم من حجز الوحدة.",
                    OwnersUnionConstants.UnitSold =>
                        "اسم المشتري مطلوب للوحدة المباعة — " +
                        "اكتب اسم من اشترى الوحدة.",
                    _ =>
                        "اسم المالك مطلوب للوحدة «ملك قائم» — " +
                        "اكتب اسم مالك الوحدة."
                });

            if (!rule.PriceAllowed && unit.SalePrice != null)
                throw new OwnersUnionException(
                    "الوحدة «ملك قائم» تُحفظ بدون سعر — احذف السعر، " +
                    "أو غيّر الحالة إن كانت الوحدة معروضة أو محجوزة " +
                    "أو مباعة فعلًا.");
            if (rule.PriceRequired && unit.SalePrice == null)
                throw new OwnersUnionException(
                    "سعر البيع مطلوب للوحدة المباعة — " +
                    "اكتب السعر الذي بيعت به الوحدة.");
            if (unit.SalePrice is <= 0)
                throw new OwnersUnionException(unit.Status switch
                {
                    OwnersUnionConstants.UnitAvailable =>
                        "سعر العرض إن كُتب يجب أن يكون أكبر من صفر — " +
                        "صحّح السعر أو اتركه فارغًا.",
                    OwnersUnionConstants.UnitReserved =>
                        "السعر المتفق عليه إن كُتب يجب أن يكون أكبر " +
                        "من صفر — صحّح السعر أو اتركه فارغًا.",
                    _ =>
                        "سعر البيع يجب أن يكون أكبر من صفر — " +
                        "صحّح سعر بيع الوحدة."
                });
        }

        /// <summary>وزن وحدة بحسب الأساس: مساحة×معامل، أو 1 للثابت.</summary>
        public static decimal WeightOf(OwnersUnit unit, string basis) =>
            basis == OwnersUnionConstants.BasisFixed
                ? 1m
                : unit.AreaSqm * unit.Coefficient;

        /// <summary>
        /// توزيع إجمالي على وحدات مشاركة. يرمي برسالة عربية عند
        /// إجمالي غير موجب، أو لا وحدات، أو أوزان صفرية في أساس
        /// المساحة (مساحة/معامل صفر لوحدة مشاركة = خطأ بيانات
        /// يُصحَّح لا نصيب صفري صامت).
        /// </summary>
        public static IReadOnlyList<OwnersShare> Distribute(
            decimal totalAmount, string basis,
            IReadOnlyList<OwnersUnit> units)
        {
            if (totalAmount <= 0)
                throw new OwnersUnionException(
                    "إجمالي المطالبة يجب أن يكون أكبر من صفر.");
            if (basis != OwnersUnionConstants.BasisAreaCoefficient
                && basis != OwnersUnionConstants.BasisFixed)
                throw new OwnersUnionException(
                    $"أساس توزيع غير معروف: {basis}.");
            var participating = units
                .Where(u => u.ParticipatesInCharges)
                .OrderBy(u => u.UnitCode, StringComparer.Ordinal)
                .ToList();
            if (participating.Count == 0)
                throw new OwnersUnionException(
                    "لا توجد وحدات مشاركة في المطالبات في هذا الاتحاد — " +
                    "أضف وحدة أو فعّل مشاركتها أولًا.");

            var weights = participating
                .Select(u => WeightOf(u, basis)).ToList();
            if (basis == OwnersUnionConstants.BasisAreaCoefficient)
            {
                var zero = participating
                    .Where((u, i) => weights[i] <= 0)
                    .Select(u => u.UnitCode).ToList();
                if (zero.Count > 0)
                    throw new OwnersUnionException(
                        "وحدات مشاركة بمساحة أو معامل صفر لا يمكن " +
                        "توزيع أساس المساحة عليها: " +
                        string.Join("، ", zero) +
                        ". صحّح المساحة/المعامل أو استثنِ الوحدة من المشاركة.");
            }
            decimal totalWeight = weights.Sum();
            if (totalWeight <= 0)
                throw new OwnersUnionException(
                    "مجموع أوزان التوزيع صفر — راجع مساحات الوحدات ومعاملاتها.");

            decimal total = RoundMoney(totalAmount);
            var amounts = weights
                .Select(w => RoundMoney(total * w / totalWeight))
                .ToList();
            decimal diff = total - amounts.Sum();
            if (diff != 0m)
            {
                int biggest = 0;
                for (int i = 1; i < weights.Count; i++)
                    if (weights[i] > weights[biggest]) biggest = i;
                amounts[biggest] = RoundMoney(amounts[biggest] + diff);
                if (amounts[biggest] < 0)
                    throw new OwnersUnionException(
                        "إجمالي المطالبة أصغر من أن يُوزَّع على هذا العدد من الوحدات.");
            }

            return participating.Select((u, i) => new OwnersShare(
                u.Id, u.UnitCode, weights[i], u.AreaSqm, amounts[i]))
                .ToList();
        }

        /// <summary>المتبقي على سطر مطالبة بعد سداداته.</summary>
        public static decimal Remaining(decimal lineAmount,
            IEnumerable<decimal> payments) =>
            RoundMoney(lineAmount - payments.Sum());

        /// <summary>حالة سطر: مسدد كليًا/جزئيًا/غير مسدد/متأخر.</summary>
        public static string LineStatus(decimal lineAmount,
            decimal paid, DateTime dueDate, DateTime today)
        {
            decimal remaining = RoundMoney(lineAmount - paid);
            if (remaining <= 0) return "مسدد";
            if (dueDate.Date < today.Date)
                return paid > 0 ? "متأخر (سداد جزئي)" : "متأخر";
            return paid > 0 ? "سداد جزئي" : "غير مسدد";
        }

        /// <summary>
        /// بيان فترة: لكل وحدة ما طُولبت به وما سددته داخل الفترة
        /// (المطالبة بتاريخ استحقاقها، والسداد بتاريخه)، وإجمالي
        /// مطالباتها وسدادها ورصيدها الكلي والمتأخر حتى اليوم.
        /// المطالبات الملغاة لا تدخل أصلًا (تُستبعد قبل الاستدعاء
        /// أو هنا بحالتها).
        /// </summary>
        public static OwnersStatement BuildStatement(
            OwnersAssociation association,
            IReadOnlyList<OwnersUnit> units,
            IReadOnlyList<OwnersCharge> charges,
            DateTime from, DateTime to, DateTime today,
            IReadOnlyList<OwnersExpense>? expenses = null)
        {
            if (to.Date < from.Date)
                throw new OwnersUnionException(
                    "نهاية فترة البيان قبل بدايتها — صحّح التاريخين.");
            var issued = charges
                .Where(c => c.Status == OwnersUnionConstants.ChargeIssued)
                .ToList();

            var rows = new List<OwnersStatementRow>();
            foreach (var unit in units
                         .OrderBy(u => u.UnitCode, StringComparer.Ordinal))
            {
                var lines = issued
                    .SelectMany(c => c.Lines
                        .Where(l => l.UnitId == unit.Id)
                        .Select(l => (Charge: c, Line: l)))
                    .ToList();
                decimal chargedInPeriod = lines
                    .Where(x => x.Charge.DueDate.Date >= from.Date
                                && x.Charge.DueDate.Date <= to.Date)
                    .Sum(x => x.Line.Amount);
                var payments = lines
                    .SelectMany(x => x.Line.Payments).ToList();
                // المعكوس خارج مسدد الفترة والكلي معًا:
                // البيان موقف حالي لا دفتر حركات.
                decimal paidInPeriod = payments
                    .Where(p => p.PaidAt.Date >= from.Date
                                && p.PaidAt.Date <= to.Date)
                    .Sum(p => p.EffectiveAmount);
                decimal totalCharged = lines.Sum(x => x.Line.Amount);
                decimal totalPaid = payments.Sum(p => p.EffectiveAmount);
                var overdue = lines
                    .Where(x => x.Charge.DueDate.Date < today.Date)
                    .Select(x => Remaining(x.Line.Amount,
                        x.Line.Payments.Select(p => p.EffectiveAmount)))
                    .Where(r => r > 0).ToList();
                rows.Add(new OwnersStatementRow(
                    unit.Id, unit.UnitCode, unit.OwnerName,
                    unit.AreaSqm, unit.Coefficient,
                    RoundMoney(chargedInPeriod), RoundMoney(paidInPeriod),
                    RoundMoney(totalCharged), RoundMoney(totalPaid),
                    RoundMoney(totalCharged - totalPaid),
                    RoundMoney(overdue.Sum()), overdue.Count));
            }

            // مصروفات الاتحاد المسجلة فقط؛ الملغية خارج كل
            // حساب وتبقى ظاهرة في شاشتها بسبب إلغائها.
            var recorded = (expenses ?? Array.Empty<OwnersExpense>())
                .Where(e => e.Status
                    == OwnersUnionConstants.ExpenseRecorded)
                .OrderBy(e => e.ExpenseDate).ThenBy(e => e.Id)
                .ToList();
            var periodExpenses = recorded
                .Where(e => e.ExpenseDate.Date >= from.Date
                            && e.ExpenseDate.Date <= to.Date)
                .ToList();
            decimal totalCollected =
                RoundMoney(rows.Sum(r => r.TotalPaid));
            decimal totalExpenses =
                RoundMoney(recorded.Sum(e => e.Amount));
            return new OwnersStatement(
                association.Name, from.Date, to.Date, rows,
                RoundMoney(rows.Sum(r => r.ChargedInPeriod)),
                RoundMoney(rows.Sum(r => r.PaidInPeriod)),
                RoundMoney(rows.Sum(r => r.Balance)),
                RoundMoney(rows.Sum(r => r.OverdueAmount)),
                RoundMoney(periodExpenses.Sum(e => e.Amount)),
                totalExpenses, totalCollected,
                RoundMoney(totalCollected - totalExpenses),
                periodExpenses);
        }

        // ---------- رسوم دورية: مواعيد الفترات ----------
        /// <summary>مدة الدورية بالأشهر؛ دورية غير معروفة خطأ عربي.</summary>
        public static int FrequencyMonths(string frequency) =>
            frequency switch
            {
                OwnersUnionConstants.FrequencyMonthly => 1,
                OwnersUnionConstants.FrequencyQuarterly => 3,
                OwnersUnionConstants.FrequencySemiAnnual => 6,
                OwnersUnionConstants.FrequencyAnnual => 12,
                _ => throw new OwnersUnionException(
                    $"دورية رسوم غير معروفة: {frequency}.")
            };

        /// <summary>
        /// استحقاق الفترة رقم <paramref name="index"/> (0 = أول
        /// فترة) مشتقًا من مرساة أول استحقاق: AddMonths من
        /// المرساة كل مرة فيثبت يوم الشهر ولا ينحرف (31 يناير،
        /// آخر فبراير، 31 مارس).
        /// </summary>
        public static DateTime OccurrenceDueDate(
            DateTime firstDueDate, string frequency, int index)
        {
            if (index < 0)
                throw new OwnersUnionException(
                    "رقم فترة الرسوم لا يكون سالبًا.");
            return firstDueDate.Date.AddMonths(
                FrequencyMonths(frequency) * index);
        }

        /// <summary>الاستحقاق التالي لخطة بعد فتراتها المولَّدة.</summary>
        public static DateTime NextDueDate(OwnersFeePlan plan) =>
            OccurrenceDueDate(plan.FirstDueDate, plan.Frequency,
                plan.GeneratedCount);

        /// <summary>
        /// سقف فترات تولَّد في ضغطة واحدة (5 سنوات شهرية): خطة
        /// أول استحقاقها قديم جدًا لا تولّد مئات المطالبات
        /// صامتًا؛ يُولَّد السقف ويبقى الباقي لضغطة تالية بعد
        /// مراجعة ما تولّد.
        /// </summary>
        public const int MaxPeriodsPerGeneration = 60;

        /// <summary>
        /// مواعيد فترات الخطة المستحقة حتى تاريخ معين ولم
        /// تُولَّد بعد، بترتيبها وبسقف الضغطة الواحدة.
        /// </summary>
        public static IReadOnlyList<DateTime> DueOccurrences(
            OwnersFeePlan plan, DateTime upTo)
        {
            var due = new List<DateTime>();
            for (int i = 0; i < MaxPeriodsPerGeneration; i++)
            {
                var date = OccurrenceDueDate(plan.FirstDueDate,
                    plan.Frequency, plan.GeneratedCount + i);
                if (date > upTo.Date) break;
                due.Add(date);
            }
            return due;
        }

        /// <summary>وصف فترة عربي للطباعة (يناير 2027 مثلًا).</summary>
        public static string PeriodLabelOf(DateTime dueDate)
        {
            string[] months =
            {
                "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
                "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر",
                "ديسمبر"
            };
            return $"{months[dueDate.Month - 1]} {dueDate.Year}";
        }

        // ---------- تنبيهات الاستحقاق ومواقف الوحدات ----------
        /// <summary>نافذة «قرب يستحق» الافتراضية بالأيام.</summary>
        public const int DefaultUpcomingDays = 7;

        /// <summary>
        /// تنبيهات استحقاق اتحاد: كل متبقٍّ على مطالبة صادرة
        /// متأخرة أو تستحق خلال النافذة، مرتبًا المتأخر أولًا
        /// ثم الأقرب استحقاقًا ثم كود الوحدة. سطر مسدد كليًا
        /// أو مطالبة ملغاة لا تنبيه له أبدًا.
        /// </summary>
        public static IReadOnlyList<OwnersDueAlert> BuildDueAlerts(
            OwnersAssociation association,
            IReadOnlyList<OwnersCharge> charges,
            DateTime today, int upcomingDays = DefaultUpcomingDays)
        {
            if (upcomingDays < 0)
                throw new OwnersUnionException(
                    "نافذة تنبيه الاستحقاق لا تكون سالبة.");
            var day = today.Date;
            var alerts = new List<OwnersDueAlert>();
            foreach (var charge in charges.Where(c =>
                         c.Status == OwnersUnionConstants.ChargeIssued))
            {
                int daysUntil = (charge.DueDate.Date - day).Days;
                if (daysUntil > upcomingDays) continue;
                foreach (var line in charge.Lines)
                {
                    decimal remaining = Remaining(line.Amount,
                        line.Payments.Select(p => p.EffectiveAmount));
                    if (remaining <= 0) continue;
                    alerts.Add(new OwnersDueAlert(
                        association.Id, association.Name,
                        charge.Id, charge.Title, charge.PeriodLabel,
                        charge.DueDate.Date, line.UnitId,
                        line.Unit?.UnitCode ?? string.Empty,
                        line.Unit?.OwnerName, remaining,
                        daysUntil < 0,
                        daysUntil < 0 ? -daysUntil : 0,
                        daysUntil > 0 ? daysUntil : 0));
                }
            }
            return alerts
                .OrderByDescending(a => a.IsOverdue)
                .ThenBy(a => a.DueDate)
                .ThenBy(a => a.UnitCode, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// موقف كل وحدة الكلي من مطالبات الاتحاد الصادرة:
        /// مطالب ومسدد ومتبقٍ ومتأخر (مبلغ وعدد أقساط) وأقرب
        /// استحقاق غير مسدد من اليوم فصاعدًا بمتبقيه.
        /// </summary>
        public static IReadOnlyList<OwnersUnitBalance> BuildUnitBalances(
            IReadOnlyList<OwnersUnit> units,
            IReadOnlyList<OwnersCharge> charges, DateTime today)
        {
            var issued = charges
                .Where(c => c.Status == OwnersUnionConstants.ChargeIssued)
                .ToList();
            var result = new List<OwnersUnitBalance>();
            foreach (var unit in units.OrderBy(
                         u => u.UnitCode, StringComparer.Ordinal))
            {
                var lines = issued
                    .SelectMany(c => c.Lines
                        .Where(l => l.UnitId == unit.Id)
                        .Select(l => (Charge: c, Line: l,
                            Remaining: Remaining(l.Amount,
                                l.Payments.Select(p => p.EffectiveAmount)))))
                    .ToList();
                decimal charged = lines.Sum(x => x.Line.Amount);
                decimal paid = lines.Sum(x =>
                    x.Line.Payments.Sum(p => p.EffectiveAmount));
                var overdue = lines
                    .Where(x => x.Charge.DueDate.Date < today.Date
                                && x.Remaining > 0).ToList();
                var next = lines
                    .Where(x => x.Charge.DueDate.Date >= today.Date
                                && x.Remaining > 0)
                    .OrderBy(x => x.Charge.DueDate)
                    .FirstOrDefault();
                result.Add(new OwnersUnitBalance(
                    unit.Id, unit.UnitCode, unit.OwnerName,
                    unit.AreaSqm, unit.Coefficient, unit.Status,
                    RoundMoney(charged), RoundMoney(paid),
                    RoundMoney(charged - paid),
                    RoundMoney(overdue.Sum(x => x.Remaining)),
                    overdue.Count,
                    next.Charge?.DueDate.Date,
                    next.Charge == null ? 0m : next.Remaining));
            }
            return result;
        }

        /// <summary>
        /// كشف وحدة مفصّل من مطالبات الاتحاد القائمة: موقف
        /// كلي مطابق لجدول مواقف الوحدات، وسطر لكل مطالبة
        /// عليها (الملغاة موسومة خارج المجاميع كما في
        /// الموقف)، وكل سداداتها بترتيب التاريخ (المعكوس
        /// موسوم بسببه وخارج المسدد). بلا إعادة حساب موازية:
        /// المسدد والمتبقي والمتأخر من نفس دوال الموقف.
        /// </summary>
        public static OwnersUnitStatement BuildUnitStatement(
            OwnersAssociation association, OwnersUnit unit,
            IReadOnlyList<OwnersCharge> charges, DateTime today)
        {
            if (association == null)
                throw new OwnersUnionException("اتحاد الكشف مطلوب.");
            if (unit == null)
                throw new OwnersUnionException("وحدة الكشف مطلوبة.");
            if (unit.AssociationId != association.Id)
                throw new OwnersUnionException(
                    "الوحدة لا تتبع هذا الاتحاد — اختر وحدة منه.");

            var balance = BuildUnitBalances(
                new[] { unit }, charges, today)[0];
            var mine = (charges ?? Array.Empty<OwnersCharge>())
                .SelectMany(c => c.Lines
                    .Where(l => l.UnitId == unit.Id)
                    .Select(l => (Charge: c, Line: l)))
                .OrderBy(x => x.Charge.DueDate)
                .ThenBy(x => x.Charge.Id)
                .ToList();

            var lines = mine.Select(x =>
            {
                bool cancelled = x.Charge.Status
                    == OwnersUnionConstants.ChargeCancelled;
                decimal paid = RoundMoney(x.Line.Payments
                    .Sum(p => p.EffectiveAmount));
                return new OwnersUnitStatementLine(
                    x.Charge.Id, x.Charge.Title,
                    x.Charge.PeriodLabel, x.Charge.DueDate.Date,
                    RoundMoney(x.Line.Amount), paid,
                    Remaining(x.Line.Amount,
                        x.Line.Payments.Select(p => p.EffectiveAmount)),
                    cancelled ? "ملغاة" : LineStatus(
                        x.Line.Amount, paid, x.Charge.DueDate, today),
                    cancelled);
            }).ToList();

            var payments = mine
                .SelectMany(x => x.Line.Payments.Select(p =>
                    (Charge: x.Charge, Payment: p)))
                .OrderBy(x => x.Payment.PaidAt)
                .ThenBy(x => x.Payment.Id)
                .Select(x => new OwnersUnitStatementPayment(
                    x.Payment.Id, x.Charge.Title,
                    x.Payment.PaidAt.Date,
                    RoundMoney(x.Payment.Amount),
                    x.Payment.Method, x.Payment.Reference,
                    x.Payment.IsReversed, x.Payment.ReversalReason,
                    x.Charge.Status
                        == OwnersUnionConstants.ChargeCancelled))
                .ToList();

            return new OwnersUnitStatement(
                association.Id, association.Name, balance,
                today.Date, lines, payments);
        }

        /// <summary>ملخص اتحاد كلي من وحداته ومطالباته ومصروفاته.</summary>
        public static OwnersAssociationSummary BuildSummary(
            OwnersAssociation association,
            IReadOnlyList<OwnersUnit> units,
            IReadOnlyList<OwnersCharge> charges,
            IReadOnlyList<OwnersExpense> expenses, DateTime today)
        {
            var balances = BuildUnitBalances(units, charges, today);
            decimal collected =
                RoundMoney(balances.Sum(b => b.TotalPaid));
            decimal totalExpenses = RoundMoney(expenses
                .Where(e => e.Status
                    == OwnersUnionConstants.ExpenseRecorded)
                .Sum(e => e.Amount));
            return new OwnersAssociationSummary(
                association.Id, association.Name,
                units.Count,
                units.Count(u => u.ParticipatesInCharges),
                RoundMoney(balances.Sum(b => b.TotalCharged)),
                collected,
                RoundMoney(balances.Sum(b => b.Remaining)),
                RoundMoney(balances.Sum(b => b.OverdueAmount)),
                balances.Sum(b => b.OverdueCount),
                totalExpenses,
                RoundMoney(collected - totalExpenses));
        }

        /// <summary>
        /// نص بيان مطبوع (A4) — نفس أرقام الشاشة حرفيًا، بلا
        /// إعادة حساب موازية. يُطبع عبر FlowDocument في الشاشة.
        /// </summary>
        public static string StatementText(OwnersStatement statement)
        {
            var ci = CultureInfo.InvariantCulture;
            string Money(decimal v) => v.ToString("#,##0.00", ci);
            var sb = new StringBuilder();
            sb.AppendLine($"بيان اتحاد الملاك — {statement.AssociationName}");
            sb.AppendLine(
                $"الفترة: من {statement.From:yyyy-MM-dd} إلى {statement.To:yyyy-MM-dd}");
            sb.AppendLine(new string('─', 72));
            sb.AppendLine(
                "الوحدة | المالك | المساحة | مطالب الفترة | مسدد الفترة | " +
                "إجمالي المطالبات | إجمالي المسدد | الرصيد | المتأخر");
            foreach (var r in statement.Rows)
            {
                sb.AppendLine(
                    $"{r.UnitCode} | {r.OwnerName ?? "—"} | " +
                    $"{r.AreaSqm.ToString("#,##0.00", ci)} م² | " +
                    $"{Money(r.ChargedInPeriod)} | {Money(r.PaidInPeriod)} | " +
                    $"{Money(r.TotalCharged)} | {Money(r.TotalPaid)} | " +
                    $"{Money(r.Balance)} | {Money(r.OverdueAmount)}" +
                    (r.OverdueCount > 0 ? $" ({r.OverdueCount} قسط)" : ""));
            }
            sb.AppendLine(new string('─', 72));
            sb.AppendLine(
                $"الإجمالي: مطالب الفترة {Money(statement.ChargedInPeriod)} جنيه، " +
                $"مسدد الفترة {Money(statement.PaidInPeriod)} جنيه، " +
                $"الرصيد الكلي {Money(statement.TotalBalance)} جنيه، " +
                $"المتأخر {Money(statement.TotalOverdue)} جنيه.");
            // مصروفات الاتحاد في الفترة سطرًا سطرًا كما سُجلت،
            // ثم رصيد صندوقه: كل محصّله المسجل ناقص كل
            // مصروفاته المسجلة (لا رصيد افتتاحي مخترع).
            sb.AppendLine(new string('─', 72));
            sb.AppendLine("مصروفات الاتحاد في الفترة:");
            if (statement.PeriodExpenses.Count == 0)
                sb.AppendLine("لا مصروفات مسجلة في هذه الفترة.");
            foreach (var expense in statement.PeriodExpenses)
            {
                sb.AppendLine(
                    $"{expense.ExpenseDate:yyyy-MM-dd} | " +
                    $"{expense.Category} | {expense.Title} | " +
                    $"{Money(expense.Amount)} جنيه" +
                    (string.IsNullOrWhiteSpace(expense.Reference)
                        ? ""
                        : $" | مرجع {expense.Reference}"));
            }
            sb.AppendLine(
                $"مصروفات الفترة {Money(statement.ExpensesInPeriod)} جنيه، " +
                $"إجمالي المصروفات {Money(statement.TotalExpenses)} جنيه، " +
                $"إجمالي المحصّل من الوحدات {Money(statement.TotalCollected)} جنيه، " +
                $"رصيد صندوق الاتحاد (محصّل − مصروفات) " +
                $"{Money(statement.FundBalance)} جنيه.");
            return sb.ToString();
        }
    }
}
