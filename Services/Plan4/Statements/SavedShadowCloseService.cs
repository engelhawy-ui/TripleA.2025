using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;

namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// خطة 4 — مهام 49/50: إقفال ظلي شهري من الدفتر المحفوظ
    /// نفسه، لا من ذاكرة تشغيل. يقرأ الشجرة والقيود المرحّلة
    /// والفترات المقفلة من <see cref="GlRepository"/>، يعيد
    /// بناء المشغّل بها (فيستمر التسلسل عبر إعادة التشغيل)،
    /// يقفل الشهر مقابل لقطة تشغيلية موقّعة الإشارة، يبني
    /// قوائم GL للشهر ويطابقها باللقطة وبنفسها، ولا يثبّت
    /// الفترة «مقفلة» إلا إذا كانت الفروق كلها صفرًا أو
    /// مفسَّرة موقّعة وفحوص القوائم كلها صفرًا.
    ///
    /// حدود معلنة: بصمة الإقفال ولقطته ترجعان للمستدعي ولا
    /// تُخزَّنان (جدول الفترة بلا عمود لهما؛ إضافتهما هجرة
    /// بقرار/بناء لاحق)، وحفظ الفترة Upsert بلا فحص
    /// RowVersion فإقفالان متزامنان من عمليتين سباقه قائم —
    /// التطبيق نسخة واحدة بقفل، والفحص هنا يعيد قراءة
    /// الفترة قبل التثبيت مباشرة. لا تفعيل رسمي هنا.
    /// </summary>
    public sealed record SavedShadowCloseResult(
        ShadowMonthClose Close,
        SavedLedgerPackage? Statements,
        IReadOnlyList<ReconciliationCheckDto> StatementChecks,
        bool PeriodPersisted,
        IReadOnlyList<string> Blockers)
    {
        public bool IsClosed => PeriodPersisted
            && Close.IsClosed && Blockers.Count == 0;
    }

    public static class SavedShadowCloseService
    {
        private static readonly string[] OfficeCashAccounts =
            { "1101", "1102", "1108" };

        public static async Task<SavedShadowCloseResult>
            CloseMonthAsync(
                GlRepository repository,
                long companyId,
                int year,
                int month,
                IReadOnlyDictionary<string, decimal>
                    operationalSnapshot,
                string closedByRef,
                int unclassifiedDocuments = 0,
                IEnumerable<ExplainedDifference>? explained = null,
                Func<DateTime>? utcNow = null,
                CancellationToken cancellationToken = default)
        {
            if (repository is null)
                throw new ArgumentNullException(nameof(repository));
            var blockers = new List<string>();
            if (string.IsNullOrWhiteSpace(closedByRef))
                blockers.Add(
                    "الإقفال الظلي بلا موقّع؛ لا إقفال مجهول.");
            var periodId = new Plan4PeriodId(year, month);
            if (!periodId.IsValid)
                blockers.Add("سنة/شهر الإقفال غير صالحين.");
            if (blockers.Count > 0)
                return Blocked(year, month, blockers,
                    unclassifiedDocuments);

            var chart = await repository.LoadChartAsync(
                companyId, cancellationToken);
            if (chart is null)
                return Blocked(year, month,
                    new[]
                    {
                        "لا شجرة حسابات محفوظة؛ لا إقفال " +
                        "على شجرة مخترعة."
                    }, unclassifiedDocuments);

            var monthEnd = periodId.LastDay;
            var entries = await repository.ListEntriesAsync(
                companyId, from: null, to: monthEnd,
                cancellationToken: cancellationToken);
            var drafts = entries
                .Where(e => e.Status == GlEntryStatus.Draft)
                .ToList();
            if (drafts.Count > 0)
                blockers.Add(
                    $"مسودات ظلية غير مرحّلة حتى نهاية الشهر " +
                    $"= {drafts.Count} ({string.Join("، ", drafts.Select(d => d.Id))})؛ " +
                    "تُرحَّل أو تُحذف قبل الإقفال.");
            var posted = entries
                .Where(e => e.Status != GlEntryStatus.Draft)
                .ToList();

            var periods = await repository.ListPeriodsAsync(
                companyId, cancellationToken);
            var closedMonths = periods
                .Where(p => p.Status
                    == Plan4GlPeriodStatus.Closed)
                .Select(p => (p.Year, p.Month))
                .ToList();
            if (!ShadowLedgerRunner.TryFromSaved(
                    chart, posted, closedMonths,
                    out var runner, out var restoreErrors))
            {
                blockers.AddRange(restoreErrors);
                return Blocked(year, month, blockers,
                    unclassifiedDocuments);
            }

            var close = runner!.CloseMonth(
                year, month, operationalSnapshot,
                unclassifiedDocuments, explained);
            blockers.AddRange(close.Blockers);

            var statements = SavedLedgerStatements.Build(
                chart, entries, periodId.FirstDay, monthEnd);
            var checks = StatementChecks(
                chart, statements, operationalSnapshot, explained);
            foreach (var check in checks.Where(c => !c.IsPassed))
                blockers.Add(
                    $"فحص قوائم «{check.NameAr}»: فرق " +
                    $"{check.Difference} (GL {check.Left} / " +
                    $"مقابل {check.Right}).");
            if (!statements.Package.IsReconciled)
                blockers.Add(
                    "حزمة قوائم GL غير متطابقة داخليًا؛ " +
                    "لا إقفال فوق قوائم مختلة.");
            if (!statements.CashFlow.IsExplained)
                blockers.Add(
                    "التدفق النقدي لا يفسر حركة النقد؛ الفرق " +
                    statements.CashFlow.Unexplained + ".");

            bool persisted = false;
            if (close.IsClosed && blockers.Count == 0)
            {
                // إعادة قراءة قبل التثبيت: إن قفلها غيرنا
                // أثناء الحساب لا نكتب فوق إقفاله.
                var fresh = await repository.LoadPeriodAsync(
                    companyId, periodId, cancellationToken);
                if (fresh?.Status == Plan4GlPeriodStatus.Closed)
                {
                    blockers.Add(
                        "الشهر قُفل أثناء الحساب؛ لم يُكتب " +
                        "فوق إقفال قائم.");
                }
                else
                {
                    await repository.SavePeriodAsync(
                        new GlPeriodEntity
                        {
                            CompanyId = companyId,
                            Year = year,
                            Month = month,
                            Status = Plan4GlPeriodStatus.Closed,
                            CloseCount =
                                (fresh?.CloseCount ?? 0) + 1,
                            ReopenCount = fresh?.ReopenCount ?? 0,
                            ClosedAtUtc =
                                (utcNow ?? (() => DateTime.UtcNow))(),
                            ClosedByRef = closedByRef.Trim(),
                            LastReopenReason =
                                fresh?.LastReopenReason,
                            LastReopenRequestedBy =
                                fresh?.LastReopenRequestedBy,
                            LastReopenApprovedBy =
                                fresh?.LastReopenApprovedBy
                        }, cancellationToken);
                    persisted = true;
                }
            }

            return new SavedShadowCloseResult(
                close, statements, checks, persisted,
                blockers.Distinct(StringComparer.Ordinal)
                    .ToList());
        }

        /// <summary>
        /// فحوص قوائم GL مقابل اللقطة التشغيلية ونفسها:
        /// ميزان كل حساب لقطة، نقد الإقفال، أعمار كل رقابي،
        /// وتوازن المركز المالي. كلها فروق يجب أن تكون صفرًا.
        /// </summary>
        public static IReadOnlyList<ReconciliationCheckDto>
            StatementChecks(
                GlChartOfAccounts chart,
                SavedLedgerPackage statements,
                IReadOnlyDictionary<string, decimal>
                    operationalSnapshot,
                IEnumerable<ExplainedDifference>? explained = null)
        {
            var snapshot = operationalSnapshot
                ?? new Dictionary<string, decimal>();
            // الفرق المفسَّر الموقّع جزء من المقابل المتوقع،
            // فلا يُحسب مرتين: مرة مقبولًا في الإقفال ومرة
            // مانعًا في القوائم.
            var explainedByCode = (explained
                    ?? Enumerable.Empty<ExplainedDifference>())
                .Where(e => e is not null
                    && !string.IsNullOrWhiteSpace(e.AccountCode)
                    && !string.IsNullOrWhiteSpace(e.Explanation)
                    && !string.IsNullOrWhiteSpace(e.SignedBy))
                .GroupBy(e => e.AccountCode.Trim(),
                    StringComparer.Ordinal)
                .ToDictionary(g => g.Key,
                    g => g.First().Amount,
                    StringComparer.Ordinal);
            decimal Snapshot(string code) =>
                (snapshot.TryGetValue(code, out var v) ? v : 0m)
                + explainedByCode.GetValueOrDefault(code);
            var checks = new List<ReconciliationCheckDto>();

            var trialRows = statements.Package.TrialBalance.Rows
                .ToDictionary(r => r.AccountCode,
                    StringComparer.Ordinal);
            foreach (string code in snapshot.Keys
                         .Select(k => k?.Trim() ?? string.Empty)
                         .Where(k => k.Length > 0)
                         .OrderBy(k => k, StringComparer.Ordinal))
            {
                decimal gl = trialRows.TryGetValue(code, out var row)
                    ? row.NetDebit : 0m;
                checks.Add(new ReconciliationCheckDto(
                    "ميزان GL مقابل التشغيلي " + code,
                    gl, Snapshot(code)));
            }

            checks.Add(new ReconciliationCheckDto(
                "نقد إقفال التدفق مقابل التشغيلي",
                statements.CashFlow.ClosingCash,
                OfficeCashAccounts.Sum(Snapshot)));
            checks.Add(new ReconciliationCheckDto(
                "توازن المركز المالي GL",
                statements.Package.FinancialPosition
                    .TotalAssets,
                statements.Package.FinancialPosition
                    .TotalLiabilitiesEquityAndResult));
            checks.Add(new ReconciliationCheckDto(
                "توازن ميزان المراجعة GL",
                statements.Package.TrialBalance
                    .TotalDebitBalances,
                statements.Package.TrialBalance
                    .TotalCreditBalances));

            foreach (var account in chart.Accounts
                         .Where(a => a.IsPostable && a.IsControl)
                         .OrderBy(a => a.Code,
                             StringComparer.Ordinal))
            {
                decimal aging = statements.PartyAging
                    .Where(a => a.AccountCode == account.Code)
                    .Sum(a => a.Total);
                checks.Add(new ReconciliationCheckDto(
                    "أعمار رقابي " + account.Code
                        + " مقابل التشغيلي",
                    aging, Snapshot(account.Code)));
            }
            return checks;
        }

        private static SavedShadowCloseResult Blocked(
            int year, int month,
            IReadOnlyList<string> blockers,
            int unclassifiedDocuments) =>
            new(new ShadowMonthClose(
                    year, month,
                    Array.Empty<ShadowMonthCloseLine>(),
                    0m, unclassifiedDocuments, string.Empty,
                    false, blockers),
                null,
                Array.Empty<ReconciliationCheckDto>(),
                false, blockers);
    }
}
