// Client360Aggregator.cs
// [خطة 4 — مسار 3/20] تجميع ملف عميل 360 درجة من DTOs:
// عقود/تراخيص/مشروعات/أرصدة/أنشطة/مستندات/مستحقات مجدولة،
// مع تنبيهات مستحقات وانتهاء وتأخر. منطق نقي حتمي: نفس
// الإدخال ونفس لحظة الحساب يعطيان نفس الملف دائمًا، بلا
// قاعدة ولا واجهة ولا ملفات ولا ساعة نظام (اللحظة تمرَّر).
// عيوب البيانات تُرصد في DataIssues ولا تُخفى، والقيم
// الشاذة تُطبَّع حتى لا تفسد الإجماليات صامتة.

namespace SimpleAccountingAppNew.Services.Plan4.Client360
{
    /// <summary>مجمّع ملف العميل 360 درجة النقي.</summary>
    public static class Client360Aggregator
    {
        private const int MaxWarningDays = 730;
        private const int MaxRecentActivities = 200;
        private const string UnclassifiedKind = "(بدون نوع)";

        /// <summary>
        /// يبني ملف العميل كاملًا. الإدخال نفسه لا يُعدَّل،
        /// والقوائم الفارغة/الغائبة أقسام فارغة لا أخطاء.
        /// </summary>
        public static Client360Profile Build(
            Client360Input input, Client360Options? options = null)
        {
            ArgumentNullException.ThrowIfNull(input);
            options ??= new Client360Options();
            var asOf = options.AsOf.Date;
            var dueSoonDays = Math.Clamp(options.DueSoonDays, 0, MaxWarningDays);
            var licenseWarningDays = Math.Clamp(
                options.LicenseExpiryWarningDays, 0, MaxWarningDays);
            var documentWarningDays = Math.Clamp(
                options.DocumentExpiryWarningDays, 0, MaxWarningDays);
            var recentLimit = Math.Clamp(
                options.RecentActivityLimit, 0, MaxRecentActivities);

            var issues = new List<Client360DataIssue>();
            var alerts = new List<Client360Alert>();
            var client = input.Client ?? new Client360ClientDto();
            if (string.IsNullOrWhiteSpace(client.Id))
            {
                issues.Add(Issue(
                    Client360DataIssueKind.MissingIdentifier, "Client",
                    string.Empty, "معرّف العميل فارغ."));
            }

            var contracts = BuildContracts(
                Clean(input.Contracts), asOf, dueSoonDays,
                issues, alerts);
            var licenses = BuildLicenses(
                Clean(input.Licenses), asOf, licenseWarningDays,
                issues, alerts);
            var projects = BuildProjects(
                Clean(input.Projects), asOf, issues, alerts);
            var balances = BuildBalances(
                Clean(input.Balances), contracts, issues);
            var activities = BuildActivities(
                Clean(input.Activities), asOf, recentLimit, issues);
            var documents = BuildDocuments(
                Clean(input.Documents), asOf, documentWarningDays,
                issues, alerts);
            var dues = BuildDues(
                Clean(input.DueItems), asOf, dueSoonDays, issues, alerts);

            if (!client.IsActive)
            {
                foreach (var money in contracts.MoneyByCurrency
                             .Where(m => m.OutstandingAmount > 0m))
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.InactiveClientWithOutstanding,
                        Client360AlertSeverity.Warning,
                        "عميل غير نشط وعليه باقي عقود مستحق",
                        NormalizeId(client.Id), null, null,
                        money.OutstandingAmount, money.Currency));
                }
            }

            var sortedAlerts = alerts
                .OrderByDescending(a => a.Severity)
                .ThenBy(a => a.Date.HasValue ? 0 : 1)
                .ThenBy(a => a.Date)
                .ThenBy(a => a.Kind)
                .ThenBy(a => a.RelatedId, StringComparer.Ordinal)
                .ThenBy(a => a.Currency, StringComparer.Ordinal)
                .ToList();
            var sortedIssues = issues
                .OrderBy(i => i.Section, StringComparer.Ordinal)
                .ThenBy(i => i.RelatedId, StringComparer.Ordinal)
                .ThenBy(i => i.Kind)
                .ThenBy(i => i.Message, StringComparer.Ordinal)
                .ToList();

            return new Client360Profile(
                client, asOf, AttentionOf(sortedAlerts),
                contracts, licenses, projects, balances,
                activities, documents, dues,
                sortedAlerts, sortedIssues);
        }

        private static Client360ContractsSection BuildContracts(
            IReadOnlyList<Client360ContractDto> contracts,
            DateTime asOf, int dueSoonDays,
            List<Client360DataIssue> issues,
            List<Client360Alert> alerts)
        {
            var lines = new List<Client360ContractLine>();
            foreach (var contract in contracts)
            {
                CheckId(issues, "Contracts", contract.Id, "عقد");
                var total = NonNegative(
                    contract.TotalAmount, issues, "Contracts",
                    contract.Id, "إجمالي العقد");
                var paid = NonNegative(
                    contract.PaidAmount, issues, "Contracts",
                    contract.Id, "المدفوع من العقد");
                if (contract.StartDate.HasValue && contract.EndDate.HasValue
                    && contract.EndDate.Value.Date
                        < contract.StartDate.Value.Date)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.EndBeforeStart, "Contracts",
                        NormalizeId(contract.Id),
                        "تاريخ نهاية العقد قبل تاريخ بدايته."));
                }

                var counts = contract.Status
                    is Client360ContractStatus.Active
                    or Client360ContractStatus.Suspended
                    or Client360ContractStatus.Completed;
                var outstanding = Money(Math.Max(total - paid, 0m));
                var overpaid = Money(Math.Max(paid - total, 0m));
                var phases = BuildBillingPhases(
                    contract, total, asOf, dueSoonDays, issues);
                lines.Add(new Client360ContractLine(
                    contract, outstanding, overpaid, counts)
                {
                    BillingPhases = phases,
                    KnownBillingPhaseAmount = Money(phases
                        .Where(p => p.Phase.Amount.HasValue)
                        .Sum(p => p.Phase.Amount!.Value)),
                    UnknownBillingPhaseCount = phases.Count(
                        p => !p.Phase.Amount.HasValue),
                    OverdueBillingPhaseCount = phases.Count(
                        p => p.IsOverdue)
                });

                if (counts && overpaid > 0m)
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.ContractOverpaid,
                        Client360AlertSeverity.Info,
                        $"مدفوع زائد عن إجمالي عقد: {DisplayName(
                            contract.Title, contract.Number, contract.Id)}",
                        NormalizeId(contract.Id), null, null,
                        overpaid, NormalizeCurrency(contract.Currency)));
                }
            }

            var money = lines
                .Where(l => l.CountsTowardTotals)
                .GroupBy(l => NormalizeCurrency(l.Contract.Currency))
                .Select(g => new Client360ContractMoneySummary(
                    g.Key,
                    Money(g.Sum(l => Math.Max(l.Contract.TotalAmount, 0m))),
                    Money(g.Sum(l => Math.Max(l.Contract.PaidAmount, 0m))),
                    Money(g.Sum(l => l.OutstandingAmount)),
                    Money(g.Sum(l => l.OverpaidAmount)),
                    g.Count()))
                .OrderBy(m => m.Currency, StringComparer.Ordinal)
                .ToList();

            return new Client360ContractsSection(
                contracts.Count,
                Enum.GetValues<Client360ContractStatus>()
                    .Select(s => new Client360ContractStatusCount(
                        s, contracts.Count(c => c.Status == s)))
                    .ToList(),
                money,
                lines
                    .OrderByDescending(l => l.OutstandingAmount)
                    .ThenBy(l => l.Contract.StartDate.HasValue ? 0 : 1)
                    .ThenByDescending(l => l.Contract.StartDate)
                    .ThenBy(l => NormalizeId(l.Contract.Id),
                        StringComparer.Ordinal)
                    .ToList())
            {
                BillingPhaseCount = lines.Sum(
                    l => l.BillingPhases.Count)
            };
        }

        /// <summary>
        /// مراحل فوترة عقد واحد: ترتيب حتمي، باقٍ مؤكد فقط
        /// إن عُرف المبلغ والمدفوع معًا، وحالة زمنية من موعد
        /// الاستحقاق وحده. مجموع المراحل المعروفة فوق
        /// إجمالي العقد أو مدفوع مرحلة فوق مبلغها عيب بيانات
        /// ظاهر لا يُخفى ولا يُسوّى صامتًا. المبلغ السالب
        /// مسموح لمرحلة عكس/تصحيح استحقاق كما هو عند مصدره.
        /// </summary>
        private static IReadOnlyList<Client360BillingPhaseLine>
            BuildBillingPhases(
                Client360ContractDto contract, decimal contractTotal,
                DateTime asOf, int dueSoonDays,
                List<Client360DataIssue> issues)
        {
            var phases = Clean(contract.BillingPhases);
            var lines = new List<Client360BillingPhaseLine>();
            foreach (var phase in phases)
            {
                CheckId(issues, "Contracts.BillingPhases",
                    phase.Id, "مرحلة فوترة");
                decimal? paid = phase.PaidAmount;
                if (paid is < 0m)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.NegativeAmount,
                        "Contracts.BillingPhases",
                        NormalizeId(phase.Id),
                        "مدفوع مرحلة الفوترة سالب وعومل غير مؤكد."));
                    paid = null;
                }
                if (phase.Amount is { } amount && amount >= 0m
                    && paid is { } paidAmount
                    && paidAmount > amount + 0.01m)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.BillingPhaseMismatch,
                        "Contracts.BillingPhases",
                        NormalizeId(phase.Id),
                        "مدفوع مرحلة الفوترة أكبر من مبلغها."));
                }

                decimal? remaining =
                    phase.Amount.HasValue && paid.HasValue
                        ? Money(Math.Max(
                            phase.Amount.Value - paid.Value, 0m))
                        : null;
                bool settled = phase.Amount is { } a
                    && a >= 0m && paid.HasValue && paid.Value >= a;
                bool openConfirmed = remaining is > 0m;
                bool overdue = openConfirmed
                    && phase.DueDate.HasValue
                    && phase.DueDate.Value.Date < asOf;
                bool dueSoon = openConfirmed
                    && phase.DueDate.HasValue
                    && phase.DueDate.Value.Date >= asOf
                    && phase.DueDate.Value.Date
                        <= asOf.AddDays(dueSoonDays);
                var status = !phase.Amount.HasValue
                    ? Client360BillingPhaseStatus.UnknownAmount
                    : settled
                        ? Client360BillingPhaseStatus.Paid
                        : overdue
                            ? Client360BillingPhaseStatus.Overdue
                            : dueSoon
                                ? Client360BillingPhaseStatus.DueSoon
                                : paid is > 0m
                                    ? Client360BillingPhaseStatus
                                        .PartiallyPaid
                                    : phase.IsAccrued
                                        ? Client360BillingPhaseStatus
                                            .Accrued
                                        : phase.DueDate.HasValue
                                            ? Client360BillingPhaseStatus
                                                .Scheduled
                                            : Client360BillingPhaseStatus
                                                .Unscheduled;
                // المدفوع المطبَّع يظهر في السطر لا السالب الخام.
                var shown = paid == phase.PaidAmount
                    ? phase
                    : phase with { PaidAmount = paid };
                lines.Add(new Client360BillingPhaseLine(
                    shown, remaining, status, overdue, dueSoon));
            }

            decimal knownSum = lines
                .Where(l => l.Phase.Amount.HasValue)
                .Sum(l => l.Phase.Amount!.Value);
            if (knownSum > contractTotal + 0.01m)
            {
                issues.Add(Issue(
                    Client360DataIssueKind.BillingPhaseMismatch,
                    "Contracts.BillingPhases",
                    NormalizeId(contract.Id),
                    "مجموع مراحل الفوترة المعروفة أكبر من "
                    + "إجمالي العقد."));
            }

            return lines
                .OrderBy(l => l.Phase.Sequence)
                .ThenBy(l => l.Phase.DueDate.HasValue ? 0 : 1)
                .ThenBy(l => l.Phase.DueDate)
                .ThenBy(l => l.Phase.BilledDate)
                .ThenBy(l => NormalizeId(l.Phase.Id),
                    StringComparer.Ordinal)
                .ToList();
        }

        private static Client360LicensesSection BuildLicenses(
            IReadOnlyList<Client360LicenseDto> licenses, DateTime asOf,
            int warningDays, List<Client360DataIssue> issues,
            List<Client360Alert> alerts)
        {
            var lines = new List<Client360LicenseLine>();
            var expiringSoon = 0;
            foreach (var license in licenses)
            {
                CheckId(issues, "Licenses", license.Id, "ترخيص");
                if (license.IssueDate.HasValue && license.ExpiryDate.HasValue
                    && license.ExpiryDate.Value.Date
                        < license.IssueDate.Value.Date)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.ExpiryBeforeIssue, "Licenses",
                        NormalizeId(license.Id),
                        "تاريخ انتهاء الترخيص قبل تاريخ إصداره."));
                }

                var live = license.Status
                    is Client360LicenseStatus.Issued
                    or Client360LicenseStatus.InProgress
                    or Client360LicenseStatus.Expired;
                int? days = license.ExpiryDate.HasValue
                    ? (license.ExpiryDate.Value.Date - asOf).Days
                    : null;
                var expired = live && (license.Status
                        == Client360LicenseStatus.Expired
                    || days is < 0);
                lines.Add(new Client360LicenseLine(license, days, expired));

                var name = DisplayName(
                    license.Title, license.Number, license.Id);
                if (expired)
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.LicenseExpired,
                        Client360AlertSeverity.Critical,
                        $"رخصة منتهية: {name}",
                        NormalizeId(license.Id),
                        license.ExpiryDate?.Date, days, null, string.Empty));
                }
                else if (live && days.HasValue
                         && days.Value <= warningDays)
                {
                    expiringSoon++;
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.LicenseExpiringSoon,
                        Client360AlertSeverity.Warning,
                        $"رخصة تنتهي قريبًا: {name}",
                        NormalizeId(license.Id),
                        license.ExpiryDate?.Date, days, null, string.Empty));
                }
            }

            return new Client360LicensesSection(
                licenses.Count,
                Enum.GetValues<Client360LicenseStatus>()
                    .Select(s => new Client360LicenseStatusCount(
                        s, licenses.Count(l => l.Status == s)))
                    .ToList(),
                lines.Count(l => l.IsExpired),
                expiringSoon,
                lines
                    .Where(l => !l.IsExpired && l.DaysToExpiry is >= 0)
                    .Select(l => l.License.ExpiryDate!.Value.Date)
                    .DefaultIfEmpty()
                    .Min() is var nearest && nearest != default
                        ? nearest
                        : null,
                lines
                    .OrderBy(l => l.IsExpired ? 0 : 1)
                    .ThenBy(l => l.DaysToExpiry.HasValue ? 0 : 1)
                    .ThenBy(l => l.DaysToExpiry)
                    .ThenBy(l => NormalizeId(l.License.Id),
                        StringComparer.Ordinal)
                    .ToList());
        }

        private static Client360ProjectsSection BuildProjects(
            IReadOnlyList<Client360ProjectDto> projects, DateTime asOf,
            List<Client360DataIssue> issues,
            List<Client360Alert> alerts)
        {
            var lines = new List<Client360ProjectLine>();
            foreach (var project in projects)
            {
                CheckId(issues, "Projects", project.Id, "مشروع");
                if (project.StartDate.HasValue
                    && project.ExpectedEndDate.HasValue
                    && project.ExpectedEndDate.Value.Date
                        < project.StartDate.Value.Date)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.EndBeforeStart, "Projects",
                        NormalizeId(project.Id),
                        "تاريخ الانتهاء المتوقع قبل تاريخ بداية المشروع."));
                }

                decimal? progress = null;
                if (project.ProgressPercent.HasValue)
                {
                    if (project.ProgressPercent.Value is < 0m or > 100m)
                    {
                        issues.Add(Issue(
                            Client360DataIssueKind.ProgressOutOfRange,
                            "Projects", NormalizeId(project.Id),
                            "نسبة إنجاز المشروع خارج 0–100 وقُيّدت بها."));
                    }
                    progress = Math.Clamp(
                        project.ProgressPercent.Value, 0m, 100m);
                }
                else if (project.Status
                         == Client360ProjectStatus.Completed)
                {
                    progress = 100m;
                }
                if (project.Status == Client360ProjectStatus.Cancelled)
                    progress = null;

                int? daysOverdue = null;
                var overdue = project.Status
                        is Client360ProjectStatus.InProgress
                        or Client360ProjectStatus.Planned
                    && project.ExpectedEndDate.HasValue
                    && project.ExpectedEndDate.Value.Date < asOf;
                if (overdue)
                {
                    daysOverdue = (asOf
                        - project.ExpectedEndDate!.Value.Date).Days;
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.ProjectOverdue,
                        Client360AlertSeverity.Warning,
                        $"مشروع تجاوز تاريخ انتهائه المتوقع: {DisplayName(
                            project.Name, null, project.Id)}",
                        NormalizeId(project.Id),
                        project.ExpectedEndDate.Value.Date,
                        -daysOverdue, null, string.Empty));
                }
                lines.Add(new Client360ProjectLine(
                    project,
                    progress.HasValue ? Money(progress.Value) : null,
                    overdue, daysOverdue));
            }

            var samples = lines
                .Where(l => l.EffectiveProgressPercent.HasValue)
                .Select(l => l.EffectiveProgressPercent!.Value)
                .ToList();
            return new Client360ProjectsSection(
                projects.Count,
                Enum.GetValues<Client360ProjectStatus>()
                    .Select(s => new Client360ProjectStatusCount(
                        s, projects.Count(p => p.Status == s)))
                    .ToList(),
                lines.Count(l => l.IsOverdue),
                samples.Count == 0 ? null : Money(samples.Average()),
                samples.Count,
                lines
                    .OrderBy(l => l.IsOverdue ? 0 : 1)
                    .ThenByDescending(l => l.DaysOverdue ?? 0)
                    .ThenBy(l => ProjectRank(l.Project.Status))
                    .ThenBy(l => l.Project.ExpectedEndDate.HasValue ? 0 : 1)
                    .ThenBy(l => l.Project.ExpectedEndDate)
                    .ThenBy(l => NormalizeId(l.Project.Id),
                        StringComparer.Ordinal)
                    .ToList());
        }

        private static Client360BalancesSection BuildBalances(
            IReadOnlyList<Client360BalanceDto> balances,
            Client360ContractsSection contracts,
            List<Client360DataIssue> issues)
        {
            foreach (var balance in balances)
                CheckId(issues, "Balances", balance.Id, "سطر رصيد");

            var byCurrency = balances
                .GroupBy(b => NormalizeCurrency(b.Currency))
                .Select(g => new Client360BalanceSummary(
                    g.Key,
                    Money(g.Where(b => b.SignedAmount > 0m)
                        .Sum(b => b.SignedAmount)),
                    Money(-g.Where(b => b.SignedAmount < 0m)
                        .Sum(b => b.SignedAmount)),
                    Money(g.Sum(b => b.SignedAmount)),
                    g.Count()))
                .OrderBy(b => b.Currency, StringComparer.Ordinal)
                .ToList();

            var currencies = contracts.MoneyByCurrency
                .Select(m => m.Currency)
                .Union(byCurrency.Select(b => b.Currency))
                .OrderBy(c => c, StringComparer.Ordinal);
            var net = currencies.Select(currency =>
            {
                var contract = contracts.MoneyByCurrency
                    .FirstOrDefault(m => m.Currency == currency);
                var independent = byCurrency
                    .FirstOrDefault(b => b.Currency == currency);
                var outstanding = contract?.OutstandingAmount ?? 0m;
                var overpaid = contract?.OverpaidAmount ?? 0m;
                var independentNet = independent?.NetAmount ?? 0m;
                return new Client360NetPositionSummary(
                    currency, outstanding, overpaid, independentNet,
                    Money(outstanding - overpaid + independentNet));
            }).ToList();

            return new Client360BalancesSection(
                balances.Count, byCurrency, net);
        }

        private static Client360ActivitiesSection BuildActivities(
            IReadOnlyList<Client360ActivityDto> activities, DateTime asOf,
            int recentLimit, List<Client360DataIssue> issues)
        {
            foreach (var activity in activities)
            {
                CheckId(issues, "Activities", activity.Id, "نشاط");
                if (activity.OccurredAt.Date > asOf)
                {
                    issues.Add(Issue(
                        Client360DataIssueKind.FutureActivity, "Activities",
                        NormalizeId(activity.Id),
                        "نشاط مؤرخ بعد لحظة الحساب."));
                }
            }

            var sorted = activities
                .OrderByDescending(a => a.OccurredAt)
                .ThenBy(a => NormalizeId(a.Id), StringComparer.Ordinal)
                .ToList();
            return new Client360ActivitiesSection(
                activities.Count,
                sorted.Count == 0 ? null : sorted[0].OccurredAt,
                activities
                    .GroupBy(a => string.IsNullOrWhiteSpace(a.Kind)
                        ? UnclassifiedKind
                        : a.Kind.Trim())
                    .Select(g => new Client360CountByKind(g.Key, g.Count()))
                    .OrderByDescending(c => c.Count)
                    .ThenBy(c => c.Kind, StringComparer.Ordinal)
                    .ToList(),
                sorted.Take(recentLimit).ToList());
        }

        private static Client360DocumentsSection BuildDocuments(
            IReadOnlyList<Client360DocumentDto> documents, DateTime asOf,
            int warningDays, List<Client360DataIssue> issues,
            List<Client360Alert> alerts)
        {
            var lines = new List<Client360DocumentLine>();
            var expiringSoon = 0;
            foreach (var document in documents)
            {
                CheckId(issues, "Documents", document.Id, "مستند");
                int? days = document.ExpiryDate.HasValue
                    ? (document.ExpiryDate.Value.Date - asOf).Days
                    : null;
                var expired = !document.IsArchived && days is < 0;
                lines.Add(new Client360DocumentLine(document, days, expired));

                var name = DisplayName(document.Title, null, document.Id);
                if (expired)
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.DocumentExpired,
                        Client360AlertSeverity.Warning,
                        $"مستند منتهٍ: {name}",
                        NormalizeId(document.Id),
                        document.ExpiryDate?.Date, days, null, string.Empty));
                }
                else if (!document.IsArchived && days.HasValue
                         && days.Value <= warningDays)
                {
                    expiringSoon++;
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.DocumentExpiringSoon,
                        Client360AlertSeverity.Info,
                        $"مستند ينتهي قريبًا: {name}",
                        NormalizeId(document.Id),
                        document.ExpiryDate?.Date, days, null, string.Empty));
                }
            }

            return new Client360DocumentsSection(
                documents.Count,
                documents.Count(d => d.IsArchived),
                lines.Count(l => l.IsExpired),
                expiringSoon,
                documents.Count(d => !d.IsArchived
                    && !d.ExpiryDate.HasValue),
                lines
                    .OrderBy(l => l.Document.IsArchived ? 1 : 0)
                    .ThenBy(l => l.DaysToExpiry.HasValue ? 0 : 1)
                    .ThenBy(l => l.DaysToExpiry)
                    .ThenBy(l => NormalizeId(l.Document.Id),
                        StringComparer.Ordinal)
                    .ToList());
        }

        private static Client360DuesSection BuildDues(
            IReadOnlyList<Client360DueItemDto> dues, DateTime asOf,
            int dueSoonDays, List<Client360DataIssue> issues,
            List<Client360Alert> alerts)
        {
            var lines = new List<Client360DueLine>();
            foreach (var due in dues)
            {
                CheckId(issues, "Dues", due.Id, "مستحق");
                var amount = NonNegative(
                    due.Amount, issues, "Dues", due.Id, "مبلغ المستحق");
                var paid = NonNegative(
                    due.PaidAmount, issues, "Dues", due.Id,
                    "المدفوع من المستحق");
                var remaining = Money(Math.Max(amount - paid, 0m));
                var days = (due.DueDate.Date - asOf).Days;
                var open = !due.IsCancelled && remaining > 0m;
                var overdue = open && days < 0;
                var dueSoon = open && days >= 0 && days <= dueSoonDays;
                lines.Add(new Client360DueLine(
                    due, remaining, days, open, overdue, dueSoon));

                var name = DisplayName(due.Title, null, due.Id);
                if (overdue)
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.OverdueDue,
                        Client360AlertSeverity.Critical,
                        $"مستحق متأخر: {name}",
                        NormalizeId(due.Id), due.DueDate.Date, days,
                        remaining, NormalizeCurrency(due.Currency)));
                }
                else if (dueSoon)
                {
                    alerts.Add(new Client360Alert(
                        Client360AlertKind.DueSoon,
                        Client360AlertSeverity.Warning,
                        $"مستحق قريب: {name}",
                        NormalizeId(due.Id), due.DueDate.Date, days,
                        remaining, NormalizeCurrency(due.Currency)));
                }
            }

            var money = lines
                .Where(l => l.IsOpen)
                .GroupBy(l => NormalizeCurrency(l.DueItem.Currency))
                .Select(g => new Client360DueMoneySummary(
                    g.Key,
                    Money(g.Where(l => l.IsOverdue)
                        .Sum(l => l.RemainingAmount)),
                    Money(g.Where(l => l.IsDueSoon)
                        .Sum(l => l.RemainingAmount)),
                    Money(g.Where(l => !l.IsOverdue && !l.IsDueSoon)
                        .Sum(l => l.RemainingAmount)),
                    Money(g.Sum(l => l.RemainingAmount))))
                .OrderBy(m => m.Currency, StringComparer.Ordinal)
                .ToList();

            var openLines = lines.Where(l => l.IsOpen).ToList();
            return new Client360DuesSection(
                dues.Count,
                openLines.Count,
                lines.Count(l => l.IsOverdue),
                lines.Count(l => l.IsDueSoon),
                openLines.Count == 0
                    ? null
                    : openLines.Min(l => l.DueItem.DueDate.Date),
                money,
                lines
                    .OrderBy(l => l.IsOpen ? 0 : 1)
                    .ThenBy(l => l.DueItem.DueDate.Date)
                    .ThenBy(l => NormalizeId(l.DueItem.Id),
                        StringComparer.Ordinal)
                    .ToList());
        }

        private static Client360AttentionLevel AttentionOf(
            IReadOnlyList<Client360Alert> alerts)
        {
            if (alerts.Count == 0)
                return Client360AttentionLevel.None;
            return alerts.Max(a => a.Severity) switch
            {
                Client360AlertSeverity.Critical =>
                    Client360AttentionLevel.Critical,
                Client360AlertSeverity.Warning =>
                    Client360AttentionLevel.Warning,
                _ => Client360AttentionLevel.Info
            };
        }

        private static int ProjectRank(Client360ProjectStatus status) =>
            status switch
            {
                Client360ProjectStatus.InProgress => 0,
                Client360ProjectStatus.OnHold => 1,
                Client360ProjectStatus.Planned => 2,
                Client360ProjectStatus.Completed => 3,
                _ => 4
            };

        private static IReadOnlyList<T> Clean<T>(
            IReadOnlyList<T>? items) where T : class =>
            items is null
                ? Array.Empty<T>()
                : items.Where(i => i is not null).ToList();

        private static void CheckId(
            List<Client360DataIssue> issues, string section,
            string? id, string label)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                issues.Add(Issue(
                    Client360DataIssueKind.MissingIdentifier, section,
                    string.Empty, $"معرّف {label} فارغ."));
            }
        }

        private static decimal NonNegative(
            decimal value, List<Client360DataIssue> issues,
            string section, string? id, string label)
        {
            if (value >= 0m)
                return value;
            issues.Add(Issue(
                Client360DataIssueKind.NegativeAmount, section,
                NormalizeId(id),
                $"{label} سالب وعومل صفرًا في الإجماليات."));
            return 0m;
        }

        private static Client360DataIssue Issue(
            Client360DataIssueKind kind, string section,
            string relatedId, string message) =>
            new(kind, section, relatedId, message);

        private static decimal Money(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static string NormalizeCurrency(string? currency) =>
            string.IsNullOrWhiteSpace(currency)
                ? string.Empty
                : currency.Trim().ToUpperInvariant();

        private static string NormalizeId(string? id) =>
            string.IsNullOrWhiteSpace(id) ? string.Empty : id.Trim();

        private static string DisplayName(
            string? title, string? number, string? id)
        {
            if (!string.IsNullOrWhiteSpace(title))
                return title.Trim();
            if (!string.IsNullOrWhiteSpace(number))
                return number.Trim();
            var normalized = NormalizeId(id);
            return normalized.Length == 0 ? "(بدون اسم)" : normalized;
        }
    }
}
