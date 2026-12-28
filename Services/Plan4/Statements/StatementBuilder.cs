
namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// بناء القوائم من قيود DTO: ميزان مراجعة، قائمة دخل، مركز مالي،
    /// مجمل ربح مشروعات، وحزمة فترة بمطابقاتها. كل قائمة تحمل تحقق
    /// التوازن الخاص بنطاقها؛ القائمة من قيود غير متوازنة تُبنى
    /// بفرقها ظاهرًا ولا تُقدَّم كمتوازنة أبدًا.
    /// </summary>
    public static class StatementBuilder
    {
        /// <summary>
        /// ميزان مراجعة تراكمي حتى تاريخ (بقيود الإقفال الواقعة حتى
        /// التاريخ). يظهر كل حساب له حركة، ولو رصيده صفريًا.
        /// </summary>
        public static TrialBalanceDto BuildTrialBalance(
            IEnumerable<StatementEntryDto> entries, DateTime asOf)
        {
            var scope = StatementScope.Select(
                entries, from: null, to: asOf, includeClosing: true);
            var verification = StatementBalanceVerifier.Verify(scope);
            var rows = StatementAggregation.ByAccount(scope)
                .Select(a => new TrialBalanceRowDto(
                    a.Code, a.Name, a.Category, a.Debit, a.Credit))
                .ToList();

            return new TrialBalanceDto(
                asOf.Date, rows,
                rows.Sum(r => r.DebitMovement),
                rows.Sum(r => r.CreditMovement),
                rows.Sum(r => r.DebitBalance),
                rows.Sum(r => r.CreditBalance),
                verification);
        }

        /// <summary>قائمة دخل فترة؛ قيود الإقفال مستبعدة ومعدودة في التحقق.</summary>
        public static IncomeStatementDto BuildIncomeStatement(
            IEnumerable<StatementEntryDto> entries, StatementPeriod period)
        {
            if (period is null)
                throw new ArgumentNullException(nameof(period));
            var scope = StatementScope.Select(
                entries, period.From, period.To, includeClosing: false);
            var verification = StatementBalanceVerifier.Verify(scope);
            var accounts = StatementAggregation.ByAccount(scope);

            return new IncomeStatementDto(
                period,
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.Revenue),
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.ProjectCost),
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.OperatingExpense),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.Revenue),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.ProjectCost),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.OperatingExpense),
                verification);
        }

        /// <summary>
        /// مركز مالي تراكمي حتى تاريخ (بقيود الإقفال). نتيجة الفترة
        /// غير المقفلة = إيرادات − تكاليف مشروعات − مصروفات تشغيلية
        /// تراكميًا حتى التاريخ، فتتوازن القائمة قبل الإقفال وبعده.
        /// </summary>
        public static FinancialPositionDto BuildFinancialPosition(
            IEnumerable<StatementEntryDto> entries, DateTime asOf)
        {
            var scope = StatementScope.Select(
                entries, from: null, to: asOf, includeClosing: true);
            var verification = StatementBalanceVerifier.Verify(scope);
            var accounts = StatementAggregation.ByAccount(scope);

            var unclosedResult =
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.Revenue) -
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.ProjectCost) -
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.OperatingExpense);

            return new FinancialPositionDto(
                asOf.Date,
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.Asset),
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.Liability),
                StatementAggregation.LinesFor(
                    accounts, StatementAccountCategory.Equity),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.Asset),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.Liability),
                StatementAggregation.TotalFor(
                    accounts, StatementAccountCategory.Equity),
                unclosedResult,
                verification);
        }

        /// <summary>
        /// مجمل ربح كل مشروع عن فترة: إيراد المشروع − تكلفته المباشرة.
        /// أسطر الإيراد/التكلفة بلا مشروع تُجمع في «غير المخصص» ولا
        /// تُوزَّع، فيطابق الإجمالي مجمل قائمة الدخل لنفس الفترة.
        /// المصروفات التشغيلية والأصول والالتزامات خارج المجمل ولو
        /// حملت بُعد مشروع.
        /// </summary>
        public static ProjectGrossStatementDto BuildProjectGross(
            IEnumerable<StatementEntryDto> entries, StatementPeriod period)
        {
            if (period is null)
                throw new ArgumentNullException(nameof(period));
            var scope = StatementScope.Select(
                entries, period.From, period.To, includeClosing: false);
            var verification = StatementBalanceVerifier.Verify(scope);

            var projects = new Dictionary<string, ProjectAggregate>(
                StringComparer.Ordinal);
            var unallocatedRevenue = 0m;
            var unallocatedCost = 0m;
            var totalRevenue = 0m;
            var totalCost = 0m;

            foreach (var line in StatementAggregation.Lines(scope))
            {
                var isRevenue =
                    line.Category == StatementAccountCategory.Revenue;
                var isCost =
                    line.Category == StatementAccountCategory.ProjectCost;
                if (!isRevenue && !isCost) continue;

                // باتجاه الطبيعة: الإيراد دائن، والتكلفة مدينة،
                // والعكسي (مرتجع/خصم) يخصم من قسمه.
                var amount = isRevenue
                    ? line.Credit - line.Debit
                    : line.Debit - line.Credit;
                if (isRevenue) totalRevenue += amount;
                else totalCost += amount;

                if (string.IsNullOrWhiteSpace(line.ProjectId))
                {
                    if (isRevenue) unallocatedRevenue += amount;
                    else unallocatedCost += amount;
                    continue;
                }

                if (!projects.TryGetValue(line.ProjectId, out var project))
                {
                    project = new ProjectAggregate(line.ProjectId);
                    projects[line.ProjectId] = project;
                }
                if (project.Name is null &&
                    !string.IsNullOrWhiteSpace(line.ProjectName))
                    project.Name = line.ProjectName;
                if (isRevenue) project.Revenue += amount;
                else project.ProjectCost += amount;
                project.AddLine(line, amount);
            }

            var rows = projects.Values
                .OrderBy(p => p.Id, StringComparer.Ordinal)
                .Select(p => new ProjectGrossRowDto(
                    p.Id, p.Name, p.Revenue, p.ProjectCost, p.DetailLines()))
                .ToList();

            return new ProjectGrossStatementDto(
                period, rows,
                unallocatedRevenue, unallocatedCost,
                totalRevenue, totalCost, verification);
        }

        /// <summary>
        /// حزمة فترة واحدة مع فحوص مطابقة بين القوائم: توازن الميزان،
        /// توازن المركز، تطابق مجمل الدخل مع مجمل المشروعات، وتوازن
        /// القيود نفسها (بقيود الإقفال) عن الفترة.
        /// </summary>
        public static StatementPackageDto BuildPackage(
            IEnumerable<StatementEntryDto> entries, StatementPeriod period)
        {
            if (entries is null)
                throw new ArgumentNullException(nameof(entries));
            if (period is null)
                throw new ArgumentNullException(nameof(period));

            // تجسيد واحد حتى لا تُقرأ مجموعة كسولة أربع مرات بنتائج مختلفة.
            var list = entries.ToList();
            var trial = BuildTrialBalance(list, period.To);
            var income = BuildIncomeStatement(list, period);
            var position = BuildFinancialPosition(list, period.To);
            var projectGross = BuildProjectGross(list, period);
            var verification =
                StatementBalanceVerifier.VerifyBalance(list, period);

            var reconciliation = new List<ReconciliationCheckDto>
            {
                new("ميزان المراجعة: أرصدة المدين = أرصدة الدائن",
                    trial.TotalDebitBalances, trial.TotalCreditBalances),
                new("المركز المالي: الأصول = الالتزامات + حقوق الملكية + النتيجة",
                    position.TotalAssets,
                    position.TotalLiabilitiesEquityAndResult),
                new("مجمل قائمة الدخل = مجمل المشروعات (بغير المخصص)",
                    income.GrossProfit, projectGross.TotalGrossProfit),
                new("قيود الفترة: إجمالي المدين = إجمالي الدائن",
                    verification.TotalDebit, verification.TotalCredit),
            };

            return new StatementPackageDto(
                period, trial, income, position, projectGross,
                verification, reconciliation);
        }

        private sealed class ProjectAggregate
        {
            private readonly Dictionary<string, AccountAggregate> _lines =
                new(StringComparer.Ordinal);

            public ProjectAggregate(string id) => Id = id;

            public string Id { get; }
            public string? Name { get; set; }
            public decimal Revenue { get; set; }
            public decimal ProjectCost { get; set; }

            public void AddLine(StatementLineDto line, decimal naturalAmount)
            {
                if (string.IsNullOrWhiteSpace(line.AccountCode)) return;
                if (!_lines.TryGetValue(line.AccountCode, out var aggregate))
                {
                    aggregate = new AccountAggregate(line);
                    _lines[line.AccountCode] = aggregate;
                }
                // التجميع بالمبلغ الطبيعي الموقّع حتى يطابق تفصيل
                // المشروع إجماليه تمامًا ولو وردت أسطر عكسية.
                if (line.Category == StatementAccountCategory.Revenue)
                    aggregate.Credit += naturalAmount;
                else
                    aggregate.Debit += naturalAmount;
            }

            public List<StatementAccountLineDto> DetailLines() =>
                _lines.Values
                    .Where(a => a.NaturalAmount != 0m)
                    .OrderBy(a => (int)a.Category)
                    .ThenBy(a => a.Code, StringComparer.Ordinal)
                    .Select(a => new StatementAccountLineDto(
                        a.Code, a.Name, a.Category, a.NaturalAmount))
                    .ToList();
        }
    }
}
