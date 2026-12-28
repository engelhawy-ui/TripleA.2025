
namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// نطاق قيود تقرير ما بعد الاستبعادات، مع عدّ المستبعد صراحة.
    /// المسودة لا تدخل أي تقرير؛ قيد الإقفال يدخل الميزان والمركز
    /// ويُستبعد من الدخل ومجمل المشروع.
    /// </summary>
    internal sealed class StatementScope
    {
        public List<StatementEntryDto> Included { get; } = new();
        public int ExcludedDraftCount { get; set; }
        public int ExcludedClosingCount { get; set; }

        public static StatementScope Select(
            IEnumerable<StatementEntryDto> entries,
            DateTime? from, DateTime? to, bool includeClosing)
        {
            if (entries is null)
                throw new ArgumentNullException(nameof(entries));

            var scope = new StatementScope();
            foreach (var entry in entries)
            {
                // القيد الفارغ يدخل النطاق ليُبلَّغ عنه في التحقق
                // بدل إسقاطه بصمت.
                if (entry is null)
                {
                    scope.Included.Add(null!);
                    continue;
                }
                if (from is not null && entry.Date.Date < from.Value.Date)
                    continue;
                if (to is not null && entry.Date.Date > to.Value.Date)
                    continue;
                if (entry.Status == StatementEntryStatus.Draft)
                {
                    scope.ExcludedDraftCount++;
                    continue;
                }
                if (entry.IsClosing && !includeClosing)
                {
                    scope.ExcludedClosingCount++;
                    continue;
                }
                scope.Included.Add(entry);
            }
            return scope;
        }
    }

    /// <summary>
    /// التحقق من توازن القيود وسلامة أسطرها قبل اعتماد أي قائمة.
    /// لا يصحّح ولا يقرّب ولا يُسقط شيئًا: كل عيب يظهر ملاحظةً
    /// بالعربية، والقائمة الناتجة تحمل التحقق معها.
    /// </summary>
    public static class StatementBalanceVerifier
    {
        /// <summary>
        /// تحقق شامل من كل القيود المرحّلة/المعكوسة (بقيود الإقفال)،
        /// أو من قيود فترة إن حُدّدت. المسودات تُعدّ وتُستبعد.
        /// </summary>
        public static BalanceVerification VerifyBalance(
            IEnumerable<StatementEntryDto> entries,
            StatementPeriod? period = null)
        {
            var scope = StatementScope.Select(
                entries, period?.From, period?.To, includeClosing: true);
            return Verify(scope);
        }

        internal static BalanceVerification Verify(StatementScope scope)
        {
            var issues = new List<StatementIssue>();
            var unbalanced = new List<UnbalancedEntryDto>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var accountDefs = new Dictionary<string,
                (string Name, StatementAccountCategory Category)>(
                StringComparer.Ordinal);
            var projectNames = new Dictionary<string, string>(
                StringComparer.Ordinal);
            var conflictReported = new HashSet<string>(StringComparer.Ordinal);

            var totalDebit = 0m;
            var totalCredit = 0m;
            var checkedCount = 0;

            foreach (var entry in scope.Included)
            {
                if (entry is null)
                {
                    issues.Add(new StatementIssue(
                        StatementIssueKind.NullEntry, null, null,
                        "يوجد قيد فارغ (null) ضمن القيود الداخلة."));
                    continue;
                }
                checkedCount++;

                if (string.IsNullOrWhiteSpace(entry.Id))
                    issues.Add(new StatementIssue(
                        StatementIssueKind.MissingEntryId, entry.Id, null,
                        "قيد بلا رقم/معرّف."));
                else if (!seenIds.Add(entry.Id))
                    issues.Add(new StatementIssue(
                        StatementIssueKind.DuplicateEntryId, entry.Id, null,
                        $"معرّف القيد {entry.Id} مكرر؛ خطر احتساب مزدوج."));

                if (entry.Lines is null || entry.Lines.Count < 2)
                    issues.Add(new StatementIssue(
                        StatementIssueKind.TooFewLines, entry.Id, null,
                        $"القيد {entry.Id} يحتاج سطرين على الأقل (مدين ودائن)."));

                foreach (var line in entry.Lines ??
                             Array.Empty<StatementLineDto>())
                {
                    if (line is null)
                    {
                        issues.Add(new StatementIssue(
                            StatementIssueKind.NullLine, entry.Id, null,
                            $"القيد {entry.Id} فيه سطر فارغ (null)."));
                        continue;
                    }

                    ValidateLine(entry, line, issues);
                    CheckAccountDefinition(
                        entry, line, accountDefs, conflictReported, issues);
                    CheckProjectName(
                        entry, line, projectNames, conflictReported, issues);
                }

                totalDebit += entry.TotalDebit;
                totalCredit += entry.TotalCredit;
                if (entry.TotalDebit != entry.TotalCredit)
                {
                    unbalanced.Add(new UnbalancedEntryDto(
                        entry.Id, entry.Date.Date,
                        entry.TotalDebit, entry.TotalCredit));
                    issues.Add(new StatementIssue(
                        StatementIssueKind.UnbalancedEntry, entry.Id, null,
                        $"القيد {entry.Id} غير متوازن: المدين " +
                        $"{entry.TotalDebit:0.00} لا يساوي الدائن " +
                        $"{entry.TotalCredit:0.00} (الفرق " +
                        $"{Math.Abs(entry.TotalDebit - entry.TotalCredit):0.00})."));
                }
            }

            return new BalanceVerification(
                checkedCount,
                scope.ExcludedDraftCount,
                scope.ExcludedClosingCount,
                totalDebit, totalCredit, unbalanced, issues);
        }

        private static void ValidateLine(
            StatementEntryDto entry, StatementLineDto line,
            List<StatementIssue> issues)
        {
            void Add(StatementIssueKind kind, string message) =>
                issues.Add(new StatementIssue(
                    kind, entry.Id, line.AccountCode, message));

            if (string.IsNullOrWhiteSpace(line.AccountCode))
                Add(StatementIssueKind.MissingAccountCode,
                    $"القيد {entry.Id}: سطر بلا كود حساب.");
            if (string.IsNullOrWhiteSpace(line.AccountName))
                Add(StatementIssueKind.MissingAccountName,
                    $"القيد {entry.Id}: الحساب {line.AccountCode} بلا اسم.");
            if (!Enum.IsDefined(line.Category))
                Add(StatementIssueKind.UndefinedCategory,
                    $"القيد {entry.Id}: تصنيف غير معروف للحساب " +
                    $"{line.AccountCode}.");
            if (line.Debit < 0m || line.Credit < 0m)
                Add(StatementIssueKind.NegativeAmount,
                    $"القيد {entry.Id}، الحساب {line.AccountCode}: مبلغ " +
                    "سالب غير مقبول؛ اعكس الجانب بدلًا من السالب.");
            if (line.Debit > 0m && line.Credit > 0m)
                Add(StatementIssueKind.BothSidesAmount,
                    $"القيد {entry.Id}، الحساب {line.AccountCode}: " +
                    "مدين ودائن معًا في سطر واحد.");
            if (line.Debit == 0m && line.Credit == 0m)
                Add(StatementIssueKind.ZeroAmount,
                    $"القيد {entry.Id}، الحساب {line.AccountCode}: مبلغ صفري.");
            if (decimal.Round(line.Debit, 2) != line.Debit ||
                decimal.Round(line.Credit, 2) != line.Credit)
                Add(StatementIssueKind.TooManyDecimals,
                    $"القيد {entry.Id}، الحساب {line.AccountCode}: مبلغ " +
                    "بأكثر من منزلتين عشريتين (قروش)؛ لا تقريب صامت.");
        }

        /// <summary>
        /// كود الحساب الواحد يجب أن يحمل الاسم والتصنيف نفسيهما في كل
        /// الأسطر؛ أي اختلاف يعني أن التجميع بالكود قد يخلط حسابين.
        /// يُبلَّغ مرة واحدة لكل كود، ويُعتمد أول تعريف في التجميع.
        /// </summary>
        private static void CheckAccountDefinition(
            StatementEntryDto entry, StatementLineDto line,
            Dictionary<string, (string Name, StatementAccountCategory Category)>
                accountDefs,
            HashSet<string> conflictReported,
            List<StatementIssue> issues)
        {
            if (string.IsNullOrWhiteSpace(line.AccountCode)) return;
            if (!accountDefs.TryGetValue(line.AccountCode, out var known))
            {
                accountDefs[line.AccountCode] =
                    (line.AccountName, line.Category);
                return;
            }
            if ((known.Name != line.AccountName ||
                 known.Category != line.Category) &&
                conflictReported.Add("account:" + line.AccountCode))
            {
                issues.Add(new StatementIssue(
                    StatementIssueKind.AccountDefinitionConflict,
                    entry.Id, line.AccountCode,
                    $"الحساب {line.AccountCode} ظهر بتعريفين مختلفين " +
                    $"({known.Name}/{known.Category} ثم " +
                    $"{line.AccountName}/{line.Category})."));
            }
        }

        private static void CheckProjectName(
            StatementEntryDto entry, StatementLineDto line,
            Dictionary<string, string> projectNames,
            HashSet<string> conflictReported,
            List<StatementIssue> issues)
        {
            if (string.IsNullOrWhiteSpace(line.ProjectId) ||
                string.IsNullOrWhiteSpace(line.ProjectName))
                return;
            if (!projectNames.TryGetValue(line.ProjectId, out var known))
            {
                projectNames[line.ProjectId] = line.ProjectName;
                return;
            }
            if (known != line.ProjectName &&
                conflictReported.Add("project:" + line.ProjectId))
            {
                issues.Add(new StatementIssue(
                    StatementIssueKind.ProjectNameConflict,
                    entry.Id, line.AccountCode,
                    $"المشروع {line.ProjectId} ظهر باسمين مختلفين " +
                    $"({known} ثم {line.ProjectName})."));
            }
        }
    }

    /// <summary>تجميع حركة حساب واحد داخل نطاق؛ أول تعريف للكود هو المعتمد.</summary>
    internal sealed class AccountAggregate
    {
        public AccountAggregate(StatementLineDto first)
        {
            Code = first.AccountCode;
            Name = first.AccountName;
            Category = first.Category;
        }

        public string Code { get; }
        public string Name { get; }
        public StatementAccountCategory Category { get; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }

        /// <summary>المبلغ باتجاه طبيعة التصنيف؛ المقابل يظهر سالبًا.</summary>
        public decimal NaturalAmount =>
            Category is StatementAccountCategory.Asset or
                        StatementAccountCategory.ProjectCost or
                        StatementAccountCategory.OperatingExpense
                ? Debit - Credit
                : Credit - Debit;
    }

    internal static class StatementAggregation
    {
        public static List<AccountAggregate> ByAccount(StatementScope scope)
        {
            var byCode = new Dictionary<string, AccountAggregate>(
                StringComparer.Ordinal);
            foreach (var line in Lines(scope))
            {
                if (string.IsNullOrWhiteSpace(line.AccountCode)) continue;
                if (!byCode.TryGetValue(line.AccountCode, out var aggregate))
                {
                    aggregate = new AccountAggregate(line);
                    byCode[line.AccountCode] = aggregate;
                }
                aggregate.Debit += line.Debit;
                aggregate.Credit += line.Credit;
            }
            return byCode.Values
                .OrderBy(a => (int)a.Category)
                .ThenBy(a => a.Code, StringComparer.Ordinal)
                .ToList();
        }

        public static IEnumerable<StatementLineDto> Lines(StatementScope scope) =>
            scope.Included
                .Where(e => e is not null && e.Lines is not null)
                .SelectMany(e => e.Lines)
                .Where(l => l is not null);

        public static List<StatementAccountLineDto> LinesFor(
            List<AccountAggregate> accounts, StatementAccountCategory category) =>
            accounts
                .Where(a => a.Category == category && a.NaturalAmount != 0m)
                .Select(a => new StatementAccountLineDto(
                    a.Code, a.Name, a.Category, a.NaturalAmount))
                .ToList();

        public static decimal TotalFor(
            List<AccountAggregate> accounts, StatementAccountCategory category) =>
            accounts.Where(a => a.Category == category)
                    .Sum(a => a.NaturalAmount);
    }
}
