using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal
{
    /// <summary>
    /// مشغّل التمرين: يولّد البيانات الوهمية، يمرّرها في
    /// مسار الظلي الحقيقي نفسه (جسر أساسي + قواعد ممتدة
    /// + مشغّل إقفال متتالٍ)، يقفل شهرًا بعد شهر مقابل
    /// الدفاتر التشغيلية الوهمية المستقلة، ثم يحكم
    /// ببوابة خروج كمية مكتوبة سلفًا ويجهّز حزمة القطع.
    ///
    /// الحكم «جاهز» يعني جاهزًا لبدء تشغيل متوازٍ حقيقي
    /// على بيانات حية — لا مفعَّلًا رسميًا ولا معفيًا من
    /// شهوره الحقيقية. أي فرق فوق السماح، أو إقفال
    /// مرفوض، أو مستند غير مصنّف، أو وسيط غير صفري،
    /// يقلب الحكم «غير جاهز» بأسبابه سطرًا سطرًا.
    /// </summary>
    public static class ShadowRehearsalRunner
    {
        private static readonly string[] TreasuryAccounts =
            { "1101", "1102", "1108", "1111" };

        public static ShadowRehearsalResult Run(
            ShadowRehearsalOptions? options = null,
            ShadowRehearsalCriteria? criteria = null)
        {
            options ??= ShadowRehearsalOptions.Default;
            criteria ??= ShadowRehearsalCriteria.Default;
            var optionErrors = options.Validate();
            if (optionErrors.Count > 0)
                return new ShadowRehearsalResult(
                    options, criteria,
                    ShadowRehearsalVerdict.InvalidOptions,
                    optionErrors,
                    Array.Empty<OpeningBalanceLine>(),
                    Array.Empty<ShadowRehearsalMonthResult>(),
                    Array.Empty<ShadowRehearsalGateCheck>(),
                    null, 0, 0, 0m, 0,
                    ShadowRehearsalGenerator.AllKinds.Count,
                    0, 0, false, null,
                    Fingerprint("invalid|"
                        + string.Join(";", optionErrors)));

            var generated = ShadowRehearsalGenerator.Generate(options);
            var chart = GlChartOfAccounts.DefaultProposedChart();
            var firstMonth = new DateOnly(
                options.StartYear, options.StartMonth, 1);
            if (!ShadowPostingBridge.TryCreate(chart,
                    ShadowPostingBridge.DefaultRules(firstMonth),
                    out var bridge, out var bridgeErrors)
                || bridge is null)
                throw new InvalidOperationException(
                    "جسر الظلي الافتراضي غير صالح: "
                    + string.Join("؛ ", bridgeErrors));
            var extended = ExtendedShadowPostingRules.Create(chart,
                ExtendedShadowPostingRules.DefaultRules(firstMonth));

            var runner = new ShadowLedgerRunner(chart);
            var allDrafts = new List<GlJournalEntry>();
            var openingDrafts = OpeningDrafts(
                chart, generated.OpeningBalances,
                generated.OpeningDate);
            var openingIngest = runner.Ingest(openingDrafts);
            allDrafts.AddRange(openingDrafts);

            var months = new List<ShadowRehearsalMonthResult>();
            string? faultAr = null;
            for (int i = 0; i < generated.Months.Count; i++)
            {
                var generatedMonth = generated.Months[i];
                bool isLast = i == generated.Months.Count - 1;
                var conversion = bridge.ConvertBatch(
                    generatedMonth.Movements);
                var (extendedEntries, extendedErrors) =
                    extended.ConvertBatch(
                        generatedMonth.ExtendedDocuments);
                int conversionErrors = conversion.ErrorsBySourceRef.Count
                    + extendedErrors.Count;

                var drafts = conversion.Entries
                    .Concat(extendedEntries)
                    .Concat(generatedMonth.PeriodEndDrafts)
                    .OrderBy(e => e.Date)
                    .ThenBy(e => e.Id, StringComparer.Ordinal)
                    .ToList();

                if (isLast && options.Fault
                    == ShadowRehearsalFault
                        .DropShadowDocumentInLastMonth)
                {
                    var dropped = generatedMonth.Movements
                        .FirstOrDefault(m => m.Kind
                            == ShadowMovementKind.ClientReceipt);
                    if (dropped is not null)
                    {
                        drafts.RemoveAll(e =>
                            e.Id == "SH-" + dropped.SourceRef);
                        faultAr =
                            "عطل محقون مقصود: مستند تحصيل "
                            + dropped.SourceRef + " بمبلغ "
                            + Money(dropped.Amount)
                            + " دخل الدفاتر التشغيلية ولم يصل الظلي.";
                    }
                }

                var ingest = runner.Ingest(drafts);
                allDrafts.AddRange(drafts);

                var snapshot = new Dictionary<string, decimal>(
                    generatedMonth.OperationalSnapshot,
                    StringComparer.Ordinal);
                if (isLast && options.Fault
                    == ShadowRehearsalFault
                        .OperationalSnapshotDriftInLastMonth)
                {
                    snapshot["1101"] =
                        snapshot.GetValueOrDefault("1101") + 1_250m;
                    faultAr =
                        "عطل محقون مقصود: لقطة الخزينة التشغيلية "
                        + "في آخر شهر منحرفة +1,250.00 عن الدفاتر.";
                }

                // مستند فشل تحويله غير مصنّف فعليًا: يمنع
                // الإقفال كما يمنعه في التشغيل الحقيقي.
                var close = runner.CloseMonth(
                    generatedMonth.Year, generatedMonth.Month,
                    snapshot, unclassifiedDocuments: conversionErrors);

                var monthEnd = new DateOnly(
                        generatedMonth.Year, generatedMonth.Month, 1)
                    .AddMonths(1).AddDays(-1);
                var trial = runner.TrialBalance(monthEnd);
                var differences = close.Lines.Select(line =>
                {
                    var account = chart.Find(line.AccountCode);
                    return new ShadowRehearsalDifferenceLine(
                        line.AccountCode,
                        account?.NameAr ?? line.AccountCode,
                        account?.IsControl ?? false,
                        account?.ControlModule
                            ?? GlSubledgerModule.None,
                        TreasuryAccounts.Contains(line.AccountCode),
                        line.ShadowBalance, line.OperationalBalance,
                        line.Difference);
                }).ToList();

                months.Add(new ShadowRehearsalMonthResult(
                    generatedMonth.Year, generatedMonth.Month,
                    generatedMonth.Documents,
                    ingest.Posted, conversionErrors,
                    ingest.Conflicts.Count, ingest.Rejected.Count,
                    generatedMonth.DocumentsByKind,
                    close, differences,
                    PartyTieOuts(chart, runner, generatedMonth,
                        trial, monthEnd),
                    trial.Values.Where(v => v > 0m).Sum(),
                    trial.Values.Sum(),
                    trial.GetValueOrDefault("1101"),
                    trial.GetValueOrDefault("1102"),
                    trial.GetValueOrDefault("1108")));
            }

            var lastMonth = generated.Months[^1];
            // اليوم التالي لآخر يوم في آخر شهر تمرين.
            var cutoverDate = new DateOnly(
                    lastMonth.Year, lastMonth.Month, 1)
                .AddMonths(1);
            var pack = ShadowRehearsalCutoverPackBuilder.Build(
                chart, runner.Entries, cutoverDate);

            // إعادة تشغيل كاملة بنفس القيود: كلها تُتخطى
            // مطابقة ولا يُرحَّل شيء ثانية (Idempotency).
            var rerun = runner.Ingest(allDrafts);

            // ترحيل متأخر لشهر مقفل يجب أن يُرفض؛ لا يُجرَّب
            // إلا إن أُقفل أول شهر فعلًا حتى لا يلوّث دفترًا
            // مفتوحًا في سيناريو فاشل أصلًا.
            bool lateRejected = false;
            if (months.Count > 0 && months[0].Close.IsClosed)
            {
                var late = GlJournalEntry.CreateManual(
                    "REHEARSAL-LATE-1",
                    new DateOnly(months[0].Year, months[0].Month, 15),
                    "تمرين: ترحيل متأخر مقصود لشهر مقفل",
                    new[]
                    {
                        GlJournalLine.DebitLine("5107", 100m,
                            new GlDimensions(CostCenterRef: "CC-HQ")),
                        GlJournalLine.CreditLine("1101", 100m)
                    });
                var lateIngest = runner.Ingest(new[] { late });
                lateRejected = lateIngest.Posted == 0
                    && lateIngest.Rejected.Count == 1;
            }

            var gateChecks = GateChecks(
                criteria, months, pack, generated,
                openingIngest, rerun, allDrafts.Count, lateRejected);
            var verdict = gateChecks.All(c => c.Passed)
                ? ShadowRehearsalVerdict.ReadyForRealParallelRun
                : ShadowRehearsalVerdict.NotReady;

            return new ShadowRehearsalResult(
                options, criteria, verdict,
                Array.Empty<string>(),
                generated.OpeningBalances, months, gateChecks,
                pack,
                months.Sum(m => m.DocumentsGenerated),
                months.Sum(m => m.EntriesPosted)
                    + openingIngest.Posted,
                generated.TotalTurnover,
                generated.KindsExercised.Count,
                generated.KindsTotal.Count,
                rerun.SkippedIdentical, rerun.Posted,
                lateRejected, faultAr,
                Fingerprint(
                    options.Seed + "|" + options.Months + "|"
                    + string.Join(",", months.Select(
                        m => m.Close.Fingerprint))
                    + "|" + pack.Fingerprint + "|" + verdict));
        }

        /// <summary>
        /// قيود افتتاح التمرين مجمّعة لكل دفتر مساعد عبر
        /// الوسيط 3107 الذي يصفر إجمالًا — نفس شكل
        /// <see cref="OpeningCutover"/> دون ادعاء توقيع:
        /// هذه أرصدة وهمية لبدء المحاكاة لا قطع رسمي.
        /// </summary>
        private static List<GlJournalEntry> OpeningDrafts(
            GlChartOfAccounts chart,
            IReadOnlyList<OpeningBalanceLine> balances,
            DateOnly openingDate)
        {
            var groups = new Dictionary<GlSubledgerModule,
                List<GlJournalLine>>();
            foreach (var balance in balances)
            {
                var account = chart.Find(balance.AccountCode)
                    ?? throw new InvalidOperationException(
                        "رصيد افتتاحي وهمي لحساب غير موجود: "
                        + balance.AccountCode);
                var module = account.IsControl
                    ? account.ControlModule
                    : GlSubledgerModule.None;
                if (!groups.TryGetValue(module, out var group))
                    groups[module] = group = new List<GlJournalLine>();
                group.Add(balance.SignedAmount > 0m
                    ? GlJournalLine.DebitLine(balance.AccountCode,
                        balance.SignedAmount, balance.Dimensions,
                        "افتتاح تمرين وهمي")
                    : GlJournalLine.CreditLine(balance.AccountCode,
                        -balance.SignedAmount, balance.Dimensions,
                        "افتتاح تمرين وهمي"));
            }
            var drafts = new List<GlJournalEntry>();
            foreach (var (module, group) in groups
                         .OrderBy(g => (int)g.Key))
            {
                decimal diff = group.Sum(l => l.Debit)
                    - group.Sum(l => l.Credit);
                var lines = group.ToList();
                if (diff > 0m)
                    lines.Add(GlJournalLine.CreditLine(
                        OpeningCutover.SuspenseAccount, diff, null,
                        "وسيط افتتاح تمرين"));
                else if (diff < 0m)
                    lines.Add(GlJournalLine.DebitLine(
                        OpeningCutover.SuspenseAccount, -diff, null,
                        "وسيط افتتاح تمرين"));
                string id = "REHEARSAL-OPENING-"
                    + (module == GlSubledgerModule.None
                        ? "GENERAL"
                        : module.ToString().ToUpperInvariant());
                drafts.Add(module == GlSubledgerModule.None
                    ? GlJournalEntry.CreateManual(id, openingDate,
                        "افتتاح تمرين محاكاة وهمي — غير موقّع", lines)
                    : GlJournalEntry.CreateFromSubledger(
                        id, openingDate,
                        "افتتاح تمرين محاكاة وهمي — غير موقّع",
                        module, "REHEARSAL-OPENING", lines));
            }
            return drafts;
        }

        private static IReadOnlyList<ShadowRehearsalPartyTieOut>
            PartyTieOuts(
                GlChartOfAccounts chart,
                ShadowLedgerRunner runner,
                ShadowRehearsalGeneratedMonth generatedMonth,
                IReadOnlyDictionary<string, decimal> trial,
                DateOnly monthEnd)
        {
            var result = new List<ShadowRehearsalPartyTieOut>();
            foreach (var (accountCode, legacyParties) in
                     generatedMonth.LegacyPartyBalancesByAccount
                         .OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                decimal legacyTotal = legacyParties.Values.Sum();
                decimal shadowControl =
                    trial.GetValueOrDefault(accountCode);
                var shadowParties = new Dictionary<string, decimal>(
                    StringComparer.Ordinal);
                foreach (var entry in runner.Entries)
                {
                    if (entry.Date > monthEnd) continue;
                    foreach (var line in entry.Lines)
                    {
                        if (line.AccountCode != accountCode) continue;
                        string party = PartyKey(
                            accountCode, line.EffectiveDimensions);
                        if (party.Length == 0) continue;
                        shadowParties[party] =
                            shadowParties.GetValueOrDefault(party)
                            + line.Debit - line.Credit;
                    }
                }
                result.Add(new ShadowRehearsalPartyTieOut(
                    accountCode,
                    chart.Find(accountCode)?.NameAr ?? accountCode,
                    legacyParties.Count(kv => kv.Value != 0m),
                    shadowParties.Count(kv => kv.Value != 0m),
                    legacyTotal, shadowControl,
                    shadowControl - legacyTotal));
            }
            return result;
        }

        /// <summary>بُعد الطرف المالك لكل رقابي كما في الدفاتر الوهمية.</summary>
        private static string PartyKey(
            string accountCode, GlDimensions dims) =>
            accountCode switch
            {
                "1103" => dims.ClientRef ?? string.Empty,
                "2101" => dims.SupplierRef ?? string.Empty,
                "1104" or "2103" or "2107" or "2108" =>
                    dims.EmployeeRef ?? string.Empty,
                "3104" or "3105" => dims.PartnerRef ?? string.Empty,
                "1110" or "1111" or "2105" =>
                    (dims.AssociationRef ?? string.Empty) + "|"
                    + (dims.FundRef ?? string.Empty),
                "1106" => dims.ProjectRef ?? string.Empty,
                "1202" => dims.CostCenterRef ?? string.Empty,
                _ => string.Empty
            };

        private static IReadOnlyList<ShadowRehearsalGateCheck>
            GateChecks(
                ShadowRehearsalCriteria criteria,
                IReadOnlyList<ShadowRehearsalMonthResult> months,
                ShadowRehearsalCutoverPack pack,
                ShadowRehearsalGeneratedData generated,
                ShadowIngestResult openingIngest,
                ShadowIngestResult rerun,
                int totalDrafts,
                bool lateRejected)
        {
            var checks = new List<ShadowRehearsalGateCheck>();
            void Check(string code, string label, string threshold,
                string actual, bool passed, string evidence) =>
                checks.Add(new ShadowRehearsalGateCheck(
                    code, label, threshold, actual, passed, evidence));

            int consecutive = 0;
            foreach (var month in months)
            {
                if (!month.Close.IsClosed) break;
                consecutive++;
            }
            Check("CONSECUTIVE-CLOSES",
                "إقفالات ظلية متتالية مقفلة فعلًا",
                "≥ " + criteria.MinConsecutiveCloses,
                consecutive.ToString(CultureInfo.InvariantCulture),
                consecutive >= criteria.MinConsecutiveCloses,
                string.Join("، ", months.Select(m =>
                    m.Label + (m.Close.IsClosed
                        ? " مقفل " + m.Close.Fingerprint
                        : " مرفوض: "
                            + string.Join("؛ ", m.Close.Blockers)))));

            decimal maxDiff = months.Count == 0 ? 0m
                : months.Max(m => m.MaxAbsDifference);
            Check("MAX-DIFFERENCE",
                "أكبر فرق مطلق لحساب رقابي/خزينة/غيره عند أي إقفال",
                "≤ " + Money(criteria.MaxAbsDifferencePerAccount),
                Money(maxDiff),
                maxDiff <= criteria.MaxAbsDifferencePerAccount,
                "الفرق = الظلي − التشغيلي الوهمي، بلا تقريب");

            decimal maxDiffPercent = months.Count == 0 ? 0m
                : months.Max(m => m.TrialBalanceDebitTotal == 0m
                    ? 0m
                    : m.MaxAbsDifference
                        / m.TrialBalanceDebitTotal * 100m);
            Check("DIFFERENCE-PERCENT",
                "أكبر فرق كنسبة من إجمالي مدين ميزان المراجعة",
                "≤ " + Percent(
                    criteria.MaxDifferencePercentOfTrialBalance),
                Percent(maxDiffPercent),
                maxDiffPercent
                    <= criteria.MaxDifferencePercentOfTrialBalance,
                "سماحيات السوق الشائعة 0.01%–0.1%؛ معيارنا صفر لأن المصدر واحد");

            int unexplained = months.Sum(m => m.Differences.Count(
                d => Math.Abs(d.Difference)
                    > criteria.MaxAbsDifferencePerAccount));
            Check("UNEXPLAINED-DIFFERENCES",
                "فروق فوق السماح بلا تفسير موقّع",
                "= 0", unexplained.ToString(
                    CultureInfo.InvariantCulture),
                unexplained == 0,
                "في التمرين لا تفسيرات موقّعة أصلًا؛ الفرق عيب يُصلح");

            int unclassified = months.Sum(m => m.ConversionErrors
                + m.IngestConflicts + m.IngestRejected)
                + openingIngest.Conflicts.Count
                + openingIngest.Rejected.Count;
            Check("UNCLASSIFIED-ZERO",
                "مستندات غير مصنّفة/مرفوضة التحويل/متعارضة",
                "= 0", unclassified.ToString(
                    CultureInfo.InvariantCulture),
                !criteria.RequireUnclassifiedZero
                    || unclassified == 0,
                criteria.RequireUnclassifiedZero
                    ? "غير مربوط = 0 شرط إقفال"
                    : "غير مشترط في المعايير الممرّرة");

            bool suspenseZero = months.All(
                    m => m.Close.SuspenseBalance == 0m)
                && pack.SuspenseAfter == 0m;
            Check("SUSPENSE-ZERO",
                "وسيط القطع 3107 صفر عند كل إقفال وفي الحزمة",
                "= 0.00",
                Money(months.Count == 0 ? 0m
                    : months.Max(m =>
                        Math.Abs(m.Close.SuspenseBalance))),
                !criteria.RequireSuspenseZero || suspenseZero,
                "وسيط الحزمة " + Money(pack.SuspenseAfter));

            int minDocuments = months.Count == 0 ? 0
                : months.Min(m => m.DocumentsGenerated);
            Check("DOCUMENTS-PER-MONTH",
                "أقل عدد مستندات مولّدة في شهر",
                "≥ " + criteria.MinDocumentsPerMonth,
                minDocuments.ToString(CultureInfo.InvariantCulture),
                minDocuments >= criteria.MinDocumentsPerMonth,
                "إجمالي " + months.Sum(m => m.DocumentsGenerated)
                    + " مستندًا، حجم أعمال وهمي "
                    + Money(generated.TotalTurnover));

            decimal coverage = generated.KindsTotal.Count == 0
                ? 0m
                : (decimal)generated.KindsExercised.Count
                    / generated.KindsTotal.Count * 100m;
            var missingKinds = generated.KindsTotal
                .Except(generated.KindsExercised).ToList();
            Check("KIND-COVERAGE",
                "تغطية أنواع المستندات (أساسي+ممتد+إقفاليات)",
                "≥ " + Percent(criteria.MinKindCoveragePercent),
                Percent(coverage) + " ("
                    + generated.KindsExercised.Count + "/"
                    + generated.KindsTotal.Count + ")",
                coverage >= criteria.MinKindCoveragePercent,
                missingKinds.Count == 0
                    ? "كل الأنواع مُرِّنت"
                    : "لم تُمارس: " + string.Join("، ", missingKinds));

            decimal maxPartyDiff = months.Count == 0 ? 0m
                : months.Max(m => m.MaxAbsPartyTieOutDifference);
            Check("PARTY-TIEOUT",
                "مطابقة أطراف الدفاتر المساعدة برقابياتها",
                "≤ " + Money(criteria.MaxAbsDifferencePerAccount),
                Money(maxPartyDiff),
                !criteria.RequirePartyTieOutZero
                    || maxPartyDiff
                        <= criteria.MaxAbsDifferencePerAccount,
                "عملاء/موردون/عهد/رواتب/شركاء/اتحاد/مخزون/إهلاك طرفًا طرفًا إجمالًا");

            bool trialBalanced = months.All(
                m => m.TrialBalanceNet == 0m);
            Check("TRIAL-BALANCE",
                "ميزان مراجعة متوازن (صافي صفر) عند كل إقفال",
                "= 0.00",
                Money(months.Count == 0 ? 0m
                    : months.Max(m => Math.Abs(m.TrialBalanceNet))),
                trialBalanced,
                "إجمالي مدين آخر شهر " + Money(months.Count == 0
                    ? 0m : months[^1].TrialBalanceDebitTotal));

            decimal minTreasury = months.Count == 0 ? 0m
                : months.Min(m => Math.Min(m.TreasuryCash,
                    Math.Min(m.TreasuryBank, m.TreasuryWallet)));
            Check("TREASURY-NON-NEGATIVE",
                "خزينة/بنك/محفظة غير سالبة عند كل إقفال",
                "≥ 0.00", Money(minTreasury),
                !criteria.RequireTreasuryNonNegative
                    || (minTreasury >= 0m
                        && generated.MinLegacyTreasuryBalance >= 0m),
                "أدنى رصيد نقدي أثناء التوليد "
                    + Money(generated.MinLegacyTreasuryBalance));

            Check("IDEMPOTENT-RERUN",
                "إعادة تشغيل كل القيود بلا ازدواج",
                "متخطى = " + totalDrafts + "، مرحّل جديد = 0",
                "متخطى = " + rerun.SkippedIdentical
                    + "، مرحّل جديد = " + rerun.Posted
                    + "، تعارض = " + rerun.Conflicts.Count,
                !criteria.RequireIdempotentRerun
                    || (rerun.SkippedIdentical == totalDrafts
                        && rerun.Posted == 0
                        && rerun.Conflicts.Count == 0),
                "مفتاح عدم تكرار من مرجع المستند");

            Check("LATE-POSTING-REJECTED",
                "ترحيل متأخر لشهر مقفل مرفوض",
                "مرفوض",
                lateRejected ? "مرفوض" : "لم يُرفض/لم يُجرَّب",
                !criteria.RequireLatePostingRejected || lateRejected,
                "قفل الفترة على طريقة Odoo/NetSuite: لا إعادة كتابة تاريخ");

            Check("CUTOVER-PACK",
                "حزمة قطع افتتاحي متوازنة وجاهزة للتوقيع (غير موقّعة)",
                "مدين = دائن، وسيط صفر، توقيع غائب صراحة",
                "مدين " + Money(pack.TotalDebit)
                    + " / دائن " + Money(pack.TotalCredit)
                    + " / وسيط " + Money(pack.SuspenseAfter)
                    + " / موقّعة: " + (pack.IsSigned ? "نعم" : "لا"),
                !criteria.RequireCutoverPackBalanced
                    || (pack.IsBalanced && !pack.IsSigned),
                "بصمة الحزمة " + pack.Fingerprint
                    + "، أرصدة " + pack.OpeningBalances.Count
                    + " سطرًا، نتيجة مرحّلة "
                    + Money(pack.PeriodResultCarriedToRetained));

            return checks;
        }

        internal static string Money(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Percent(decimal value) =>
            value.ToString("0.0000", CultureInfo.InvariantCulture)
            + "%";

        private static string Fingerprint(string content)
        {
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(content));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
