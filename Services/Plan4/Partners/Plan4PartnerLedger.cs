
namespace SimpleAccountingAppNew.Services.Plan4.Partners
{
    /// <summary>
    /// دفتر الشركاء النقي: كشف رأس مال وحساب جارٍ لكل شريك عن
    /// فترة، وأرصدة بتاريخ، وفحص مسحوبات قبل قيدها. رأس المال
    /// والجاري حسابان منفصلان: المسحوبات تُخصم من الجاري لا
    /// من رأس المال، وردّ رأس المال حركة رأس مال لا مسحوبات.
    /// لا قاعدة بيانات ولا قيد فعلي هنا؛ الناتج للمراجعة والقيد
    /// عند المستدعي بصلاحياته ومساره القائم.
    /// </summary>
    public static class Plan4PartnerLedger
    {
        /// <summary>
        /// كشوف كل الشركاء عن الفترة مرتبة برقم الشريك. حركات
        /// ما قبل الفترة تُرحَّل إلى الافتتاحي، وحركات ما بعدها
        /// خارج الكشف. رأس مال يصير سالبًا في أي يوم حتى نهاية
        /// الفترة خطأ بيانات يُرفض (حركات اليوم الواحد مصفّاة).
        /// </summary>
        public static IReadOnlyList<Plan4PartnerStatement> BuildStatements(
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            IReadOnlyList<Plan4OpeningBalances>? openingBalances = null,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements = null,
            IReadOnlyList<Plan4CurrentEntry>? currentEntries = null)
        {
            Plan4PartnerValidation.Period(period);
            var orderedPartners = Plan4PartnerValidation.Partners(partners);
            var partnerIds = orderedPartners
                .Select(p => p.PartnerId).ToHashSet();
            var openings = Plan4PartnerValidation.Openings(
                openingBalances, partnerIds);
            var movements = Plan4PartnerValidation.CapitalMovements(
                capitalMovements, partnerIds);
            var entries = Plan4PartnerValidation.CurrentEntries(
                currentEntries, partnerIds);

            var statements = new List<Plan4PartnerStatement>();
            foreach (var partner in orderedPartners)
            {
                openings.TryGetValue(partner.PartnerId, out var opening);
                decimal openingCapital = opening?.Capital ?? 0m;
                decimal openingCurrent = opening?.Current ?? 0m;

                var ownMovements = movements
                    .Where(m => m.PartnerId == partner.PartnerId).ToList();
                var ownEntries = entries
                    .Where(e => e.PartnerId == partner.PartnerId).ToList();

                EnsureCapitalNeverNegative(
                    partner.PartnerId, openingCapital, ownMovements,
                    period.ToInclusive);

                decimal statementOpeningCapital = openingCapital
                    + ownMovements
                        .Where(m => m.Date < period.From)
                        .Sum(m => m.SignedAmount);
                decimal statementOpeningCurrent = openingCurrent
                    + ownEntries
                        .Where(e => e.Date < period.From)
                        .Sum(e => e.SignedAmount);

                var periodMovements = ownMovements
                    .Where(m => period.Contains(m.Date)).ToList();
                var periodEntries = ownEntries
                    .Where(e => period.Contains(e.Date)).ToList();

                decimal capital = statementOpeningCapital;
                decimal current = statementOpeningCurrent;
                var lines = new List<Plan4PartnerStatementLine>();

                // خط زمني واحد للحسابين؛ عند تساوي التاريخ تُعرض
                // حركات رأس المال قبل قيود الجاري ثم بالمعرف،
                // ترتيب عرض ثابت لا يؤثر في الإقفال.
                var timeline = new List<(
                    DateOnly Date, int AccountOrder, string Id,
                    Plan4CapitalMovement? Movement,
                    Plan4CurrentEntry? Entry)>();
                foreach (var movement in periodMovements)
                    timeline.Add((movement.Date, 0, movement.Id,
                        movement, null));
                foreach (var entry in periodEntries)
                    timeline.Add((entry.Date, 1, entry.Id, null, entry));

                foreach (var item in timeline
                    .OrderBy(t => t.Date)
                    .ThenBy(t => t.AccountOrder)
                    .ThenBy(t => t.Id, StringComparer.Ordinal))
                {
                    if (item.Movement != null)
                    {
                        capital += item.Movement.SignedAmount;
                        lines.Add(new Plan4PartnerStatementLine(
                            item.Date, item.Movement.Id,
                            Plan4PartnerAccount.Capital,
                            item.Movement.Kind.ToString(),
                            item.Movement.SignedAmount,
                            capital, current,
                            item.Movement.Description));
                    }
                    else if (item.Entry != null)
                    {
                        current += item.Entry.SignedAmount;
                        lines.Add(new Plan4PartnerStatementLine(
                            item.Date, item.Entry.Id,
                            Plan4PartnerAccount.Current,
                            item.Entry.Kind.ToString(),
                            item.Entry.SignedAmount,
                            capital, current,
                            item.Entry.Description));
                    }
                }

                decimal SumKind(Plan4CurrentEntryKind kind) =>
                    periodEntries.Where(e => e.Kind == kind)
                        .Sum(e => e.Amount);

                statements.Add(new Plan4PartnerStatement(
                    partner.PartnerId,
                    partner.Name,
                    period,
                    statementOpeningCapital,
                    periodMovements
                        .Where(m => m.Kind
                            == Plan4CapitalMovementKind.Contribution)
                        .Sum(m => m.Amount),
                    periodMovements
                        .Where(m => m.Kind
                            == Plan4CapitalMovementKind.ReturnOfCapital)
                        .Sum(m => m.Amount),
                    capital,
                    statementOpeningCurrent,
                    SumKind(Plan4CurrentEntryKind.ProfitShare),
                    SumKind(Plan4CurrentEntryKind.LossShare),
                    SumKind(Plan4CurrentEntryKind.WorkCompensation),
                    SumKind(Plan4CurrentEntryKind.InterestOnCapital),
                    SumKind(Plan4CurrentEntryKind.Drawings),
                    SumKind(Plan4CurrentEntryKind.GoodsDrawn),
                    periodEntries
                        .Where(e => e.Kind
                            == Plan4CurrentEntryKind.Adjustment)
                        .Sum(e => e.Amount),
                    current,
                    lines));
            }
            return statements;
        }

        /// <summary>
        /// رصيد رأس مال شريك في نهاية يوم asOf: الافتتاحي قبل
        /// أقدم حركة زائد الحركات حتى ذلك اليوم (الحركات
        /// الممررة خاصة بهذا الشريك وحده). سالب في أي يوم
        /// حتى asOf يُرفض.
        /// </summary>
        public static decimal CapitalBalanceAsOf(
            int partnerId,
            decimal openingCapital,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements,
            DateOnly asOf)
        {
            if (partnerId <= 0)
                throw new ArgumentException(
                    "رقم الشريك يجب أن يكون أكبر من صفر.",
                    nameof(partnerId));
            Plan4PartnerMoney.EnsurePennyExact(
                openingCapital, nameof(openingCapital));
            if (openingCapital < 0m)
                throw new ArgumentException(
                    "رأس المال الافتتاحي لا يكون سالبًا.",
                    nameof(openingCapital));
            if (asOf == DateOnly.MinValue)
                throw new ArgumentException(
                    "تاريخ الرصيد مطلوب.", nameof(asOf));

            var movements = Plan4PartnerValidation.CapitalMovements(
                capitalMovements, new HashSet<int> { partnerId });
            EnsureCapitalNeverNegative(
                partnerId, openingCapital, movements, asOf);
            return openingCapital + movements
                .Where(m => m.Date <= asOf)
                .Sum(m => m.SignedAmount);
        }

        /// <summary>
        /// رصيد جارٍ شريك في نهاية يوم asOf موقّعًا: موجب دائن
        /// له، سالب مدين عليه. القيود الممررة خاصة به وحده.
        /// </summary>
        public static decimal CurrentBalanceAsOf(
            int partnerId,
            decimal openingCurrent,
            IReadOnlyList<Plan4CurrentEntry>? currentEntries,
            DateOnly asOf)
        {
            if (partnerId <= 0)
                throw new ArgumentException(
                    "رقم الشريك يجب أن يكون أكبر من صفر.",
                    nameof(partnerId));
            Plan4PartnerMoney.EnsurePennyExact(
                openingCurrent, nameof(openingCurrent));
            if (asOf == DateOnly.MinValue)
                throw new ArgumentException(
                    "تاريخ الرصيد مطلوب.", nameof(asOf));

            var entries = Plan4PartnerValidation.CurrentEntries(
                currentEntries, new HashSet<int> { partnerId });
            return openingCurrent + entries
                .Where(e => e.Date <= asOf)
                .Sum(e => e.SignedAmount);
        }

        /// <summary>
        /// فحص مسحوبات مقترحة (نقدية أو عينية بقيمتها) قبل
        /// قيدها، بلا أي أثر جانبي. الرصيد قبلها يشمل قيود
        /// الجاري حتى يومها، ومسحوبات شهرها تشمل كل مسحوبات
        /// الشهر المسجلة نقدية وعينية. مسحوبات بتاريخ بعد
        /// asOf (مستقبلية) تُرفض، وتجاوز الجاري الدائن أو
        /// الحد الشهري خطأ مانع ما لم تسمح السياسة صراحة
        /// فيبقى تحذيرًا معلنًا. رأس المال لا يُلمس أبدًا هنا،
        /// والقيود الممررة خاصة بهذا الشريك وحده.
        /// </summary>
        public static Plan4DrawingsDecision EvaluateDrawings(
            int partnerId,
            decimal proposedAmount,
            DateOnly proposedDate,
            DateOnly asOf,
            decimal openingCurrent = 0m,
            IReadOnlyList<Plan4CurrentEntry>? currentEntries = null,
            Plan4DrawingsPolicy? policy = null)
        {
            if (partnerId <= 0)
                throw new ArgumentException(
                    "رقم الشريك يجب أن يكون أكبر من صفر.",
                    nameof(partnerId));
            Plan4PartnerMoney.EnsurePositivePenny(
                proposedAmount, nameof(proposedAmount));
            Plan4PartnerMoney.EnsurePennyExact(
                openingCurrent, nameof(openingCurrent));
            if (proposedDate == DateOnly.MinValue
                || asOf == DateOnly.MinValue)
                throw new ArgumentException(
                    "تاريخ المسحوبات وتاريخ الفحص مطلوبان.",
                    nameof(proposedDate));
            policy ??= new Plan4DrawingsPolicy();
            if (policy.MonthlyLimit.HasValue)
            {
                Plan4PartnerMoney.EnsurePennyExact(
                    policy.MonthlyLimit.Value, nameof(policy));
                if (policy.MonthlyLimit.Value < 0m)
                    throw new ArgumentException(
                        "الحد الشهري للمسحوبات لا يكون سالبًا.",
                        nameof(policy));
            }

            var entries = Plan4PartnerValidation.CurrentEntries(
                currentEntries, new HashSet<int> { partnerId });

            decimal balanceBefore = openingCurrent + entries
                .Where(e => e.Date <= proposedDate)
                .Sum(e => e.SignedAmount);
            decimal balanceAfter = balanceBefore - proposedAmount;
            decimal drawnInMonthBefore = entries
                .Where(e => e.IsDrawings
                    && e.Date.Year == proposedDate.Year
                    && e.Date.Month == proposedDate.Month)
                .Sum(e => e.Amount);
            decimal drawnInMonthAfter =
                drawnInMonthBefore + proposedAmount;

            var errors = new List<string>();
            var warnings = new List<string>();

            if (proposedDate > asOf)
                errors.Add(
                    "المسحوبات بتاريخ مستقبلي لا تُقيَّد؛ "
                    + "قيّدها في يوم صرفها الفعلي.");

            if (balanceAfter < 0m)
            {
                string message =
                    $"المسحوبات تتجاوز رصيد الجاري الدائن؛ "
                    + $"يصبح الشريك مدينًا بمبلغ {-balanceAfter:0.00}.";
                if (policy.AllowCurrentOverdraw)
                    warnings.Add(message + " مسموح بالسياسة المعلنة.");
                else
                    errors.Add(message);
            }

            decimal? limitRemainingAfter = null;
            if (policy.MonthlyLimit.HasValue)
            {
                limitRemainingAfter =
                    policy.MonthlyLimit.Value - drawnInMonthAfter;
                if (drawnInMonthAfter > policy.MonthlyLimit.Value)
                {
                    string message =
                        $"مسحوبات الشهر تصبح {drawnInMonthAfter:0.00} "
                        + $"متجاوزة الحد الشهري "
                        + $"{policy.MonthlyLimit.Value:0.00}.";
                    if (policy.AllowExceedMonthlyLimit)
                        warnings.Add(
                            message + " مسموح بالسياسة المعلنة.");
                    else
                        errors.Add(message);
                }
            }

            return new Plan4DrawingsDecision(
                errors.Count == 0,
                balanceBefore,
                balanceAfter,
                drawnInMonthBefore,
                drawnInMonthAfter,
                limitRemainingAfter,
                errors,
                warnings);
        }

        /// <summary>
        /// رأس المال لا يصير سالبًا في أي يوم حتى through:
        /// يُفحص صافي كل يوم على حدة، فمساهمة وردّ في اليوم
        /// نفسه يُصفّيان معًا بلا ترتيب مفترض داخل اليوم.
        /// </summary>
        internal static void EnsureCapitalNeverNegative(
            int partnerId,
            decimal openingCapital,
            IReadOnlyList<Plan4CapitalMovement> movements,
            DateOnly through)
        {
            decimal balance = openingCapital;
            foreach (var day in movements
                .Where(m => m.PartnerId == partnerId && m.Date <= through)
                .GroupBy(m => m.Date)
                .OrderBy(g => g.Key))
            {
                balance += day.Sum(m => m.SignedAmount);
                if (balance < 0m)
                    throw new ArgumentException(
                        $"رأس مال الشريك {partnerId} يصير سالبًا "
                        + $"({balance:0.00}) في {day.Key:yyyy-MM-dd}؛ "
                        + "ردّ رأس المال لا يتجاوز رأس المال القائم، "
                        + "والزائد مسحوبات من الجاري لا ردّ رأس مال.",
                        nameof(movements));
            }
        }
    }
}
