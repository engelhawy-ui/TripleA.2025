// ShadowGuardLogic.cs
// حراس تحقق الدفتر الظلّي (قراءة فقط): يجمع في تقرير واحد
// ما يجب أن يراه المحاسب قبل أي اعتماد لاحق — توازن الميزان،
// مطابقة الرسمي إجمالًا ولكل حساب، غير المربوط وأسبابه،
// كسور دون القرش وخطة decimal ببواباتها المغلقة، عهد سالبة،
// أرصدة عكس طبيعتها، حركات مستقبلية مستبعدة من اللقطة،
// ومعرّفات مكررة. لا حفظ ولا منع حفظ هنا: فرض حارس على
// مسارات الإدخال/الإقفال وفتح بوابات decimal قرارات
// الباشمهندس/سند، وهذا التقرير دليلها لا بديلها.
using System.Globalization;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    public enum ShadowGuardSeverity
    {
        Info,
        Warning,
        Blocker,
    }

    /// <summary>ملاحظة حارس واحدة: خطورة وكود ثابت ونص عربي.</summary>
    public sealed record ShadowGuardFinding(
        ShadowGuardSeverity Severity,
        string Code,
        string MessageArabic);

    /// <summary>
    /// تقرير الحراس الكامل للقطة: ملاحظات مرتبة بالأخطر،
    /// وتحليل decimal لمبالغ الحركات حتى التاريخ، وقرار
    /// خطة التنفيذ ببواباتها (مغلقة ما لم يمررها المستدعي
    /// صراحة — الشاشة تمررها مغلقة لأن فتحها قرار خارجي).
    /// </summary>
    public sealed record ShadowGuardReport(
        IReadOnlyList<ShadowGuardFinding> Findings,
        TreasuryDecimalAnalysis DecimalAnalysis,
        TreasuryDecimalPlanDecision DecimalPlanDecision,
        int FutureMovementCount,
        int NegativeCustodyPersonCount)
    {
        public int BlockerCount => Findings.Count(
            f => f.Severity == ShadowGuardSeverity.Blocker);
        public int WarningCount => Findings.Count(
            f => f.Severity == ShadowGuardSeverity.Warning);
        public bool HasBlockers => BlockerCount > 0;
    }

    public static class ShadowGuardLogic
    {
        private static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        /// <summary>
        /// تقييم لقطة ظلّية. movements كل الحركات الممررة
        /// (المستقبلية منها تُعدّ وتُستبعد من التحليل)،
        /// وabnormalAccountCodes أكواد أرصدة عكس طبيعتها من
        /// دفتر الشاشة. لا شيء يُكتب أو يُمنع هنا.
        /// </summary>
        public static ShadowGuardReport Evaluate(
            IEnumerable<TreasuryTransaction> movements,
            DateTime asOf,
            ShadowMappingResult mapping,
            ShadowReconciliation reconciliation,
            IEnumerable<string>? abnormalAccountCodes = null,
            TreasuryDecimalGates? decimalGates = null)
        {
            ArgumentNullException.ThrowIfNull(movements);
            ArgumentNullException.ThrowIfNull(mapping);
            ArgumentNullException.ThrowIfNull(reconciliation);
            var all = movements.ToList();
            var asOfList = all
                .Where(m => m.Date.Date <= asOf.Date).ToList();
            int futureCount = all.Count - asOfList.Count;
            var findings = new List<ShadowGuardFinding>();

            void Add(ShadowGuardSeverity severity, string code,
                string message) =>
                findings.Add(new ShadowGuardFinding(
                    severity, code, message));

            // --- توازن ومطابقة ---
            if (!reconciliation.TrialBalanceIsBalanced)
                Add(ShadowGuardSeverity.Blocker, "TRIAL-UNBALANCED",
                    "ميزان المراجعة الظلّي غير متوازن — عيب قيود يُراجع قبل أي اعتماد.");
            if (reconciliation.PostingErrorsArabic.Count > 0)
                Add(ShadowGuardSeverity.Blocker, "POSTING-ERRORS",
                    $"{reconciliation.PostingErrorsArabic.Count} قيدًا ظلّيًا لم يُرحَّل ذاكريًا: "
                    + string.Join("؛ ",
                        reconciliation.PostingErrorsArabic));
            if (reconciliation.IsExactMatch)
                Add(ShadowGuardSeverity.Info, "EXACT-MATCH",
                    "الدفتر الظلّي يعيد إنتاج الرصيد الرسمي حرفيًا إجمالًا ولكل حساب (كاش/بنك/محفظة/عهد).");
            else if (reconciliation.IsFullyExplained)
                Add(ShadowGuardSeverity.Warning, "EXPLAINED-DIFF",
                    $"فرق {Money(reconciliation.Difference)} مفسَّر بالكامل بأثر غير المربوط إجمالًا ولكل حساب — لا تسوية صامتة، والحسم بمقابلات مقرَّرة.");
            else
            {
                Add(ShadowGuardSeverity.Blocker, "UNEXPLAINED-DIFF",
                    $"فرق غير مفسَّر: إجمالي {Money(reconciliation.Difference)} مقابل أثر غير مربوط {Money(reconciliation.UnmappedOfficialDelta)} — لا اعتماد ولا إقفال حتى يُفسَّر.");
                if (!reconciliation.IsPerAccountFullyExplained)
                    Add(ShadowGuardSeverity.Blocker,
                        "UNEXPLAINED-PER-ACCOUNT",
                        "فروق حسابات غير مفسَّرة بغير مربوطها: "
                        + $"كاش {Money(reconciliation.CashDifference)} (غير مربوطه {Money(reconciliation.UnmappedCashDelta)})، "
                        + $"بنك {Money(reconciliation.BankDifference)} ({Money(reconciliation.UnmappedBankDelta)})، "
                        + $"محفظة {Money(reconciliation.WalletDifference)} ({Money(reconciliation.UnmappedWalletDelta)})، "
                        + $"عهد {Money(reconciliation.CustodyDifference)} ({Money(reconciliation.UnmappedCustodyDelta)}).");
            }

            // --- غير مربوط ومتخطًّى ---
            var unmappedAsOf = mapping.Unmapped
                .Where(u => u.Date.Date <= asOf.Date).ToList();
            int subPiastreUnmapped = unmappedAsOf.Count(
                u => u.ReasonArabic.Contains("REAL"));
            if (unmappedAsOf.Count > 0)
                Add(ShadowGuardSeverity.Warning, "UNMAPPED",
                    $"{unmappedAsOf.Count} حركة غير مربوطة بمقابل مقرَّر"
                    + (subPiastreUnmapped > 0
                        ? $" منها {subPiastreUnmapped} بكسر دون القرش (REAL)"
                        : string.Empty)
                    + " — تبقى معلنة ولا تُخترع لها مقابلات.");
            var skippedWithDelta = mapping.Skipped
                .Where(s => s.Date.Date <= asOf.Date
                    && s.OfficialDelta != 0m).ToList();
            if (skippedWithDelta.Count > 0)
                Add(ShadowGuardSeverity.Blocker, "SKIPPED-WITH-DELTA",
                    $"{skippedWithDelta.Count} حركة متخطاة رغم أثر رسمي غير صفري ("
                    + string.Join("؛ ", skippedWithDelta.Select(s =>
                        $"حركة {s.TreasuryTransactionId} أثرها {Money(s.OfficialDelta)}"))
                    + ") — التخطي هنا يخفي فرقًا، يُراجع الربط.");
            int custodyTransfers = mapping.Skipped.Count(s =>
                s.Date.Date <= asOf.Date
                && TreasuryBalanceService.IsCustodyAccount(s.FromAccount)
                && TreasuryBalanceService.IsCustodyAccount(s.ToAccount)
                && !string.Equals(s.FromAccount, s.ToAccount,
                    StringComparison.Ordinal));
            if (custodyTransfers > 0)
                Add(ShadowGuardSeverity.Info, "CUSTODY-TRANSFERS",
                    $"{custodyTransfers} تحويل عهدة لعهدة داخل حساب العهد الموحّد 1104 — إجمالي العهد ثابت وتفصيل الأشخاص في الرسمي فقط حتى يُقرَّر حساب فرعي لكل شخص.");

            // --- سلامة المدخلات ---
            var duplicateIds = asOfList.GroupBy(m => m.Id)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key).ToList();
            if (duplicateIds.Count > 0)
                Add(ShadowGuardSeverity.Blocker, "DUPLICATE-IDS",
                    "معرّفات حركات مكررة في اللقطة (قيود ظلّية متصادمة): "
                    + string.Join("، ", duplicateIds) + ".");
            int negativeAmounts = asOfList.Count(m => m.Amount < 0m);
            if (negativeAmounts > 0)
                Add(ShadowGuardSeverity.Info, "NEGATIVE-AMOUNTS",
                    $"{negativeAmounts} حركة بمبلغ سالب — عُكست جوانبها كما يعكسها الرصيد الرسمي حرفيًا.");
            if (futureCount > 0)
                Add(ShadowGuardSeverity.Info, "FUTURE-EXCLUDED",
                    $"{futureCount} حركة بتاريخ بعد {asOf.Date:yyyy-MM-dd} مستبعدة من اللقطة ولا تفسّر فروقها.");

            // --- عهد وأرصدة عكس الطبيعة ---
            var breakdown = TreasuryBalanceService
                .GetBreakdown(asOfList);
            var negativeCustody = breakdown.CustodyByPerson
                .Where(p => p.Value < 0m)
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .ToList();
            if (negativeCustody.Count > 0)
                Add(ShadowGuardSeverity.Warning, "NEGATIVE-CUSTODY",
                    $"{negativeCustody.Count} عهدة سالبة لدى: "
                    + string.Join("؛ ", negativeCustody.Select(p =>
                        $"{p.Key} {Money(p.Value)}"))
                    + " — تُراجع ولا تُخفى، ولا تُصفّى من الشاشة.");
            var abnormal = (abnormalAccountCodes
                    ?? Array.Empty<string>()).ToList();
            if (abnormal.Count > 0)
                Add(ShadowGuardSeverity.Warning, "ABNORMAL-BALANCES",
                    "حسابات ظلّية برصيد عكس طبيعتها: "
                    + string.Join("، ", abnormal) + ".");

            // --- خطة decimal: تحليل وبوابات، لا تنفيذ ---
            // العينة مبالغ حركات اللقطة موسومة بالحساب الرسمي
            // المتأثر (أو نوع الحركة للخارجي)؛ التحليل على
            // المبالغ لا على الرصيد، ولا يغيّر رقمًا.
            var samples = asOfList.Select(m => new TreasuryAmountSample(
                TreasuryBalanceService.IsOfficialAccount(m.ToAccount)
                    ? m.ToAccount!
                    : TreasuryBalanceService.IsOfficialAccount(
                            m.FromAccount)
                        ? m.FromAccount!
                        : m.Type.ToString(),
                m.Amount)).ToList();
            var analysis = TreasuryDecimalMigrationPlan.Analyze(samples);
            var gates = decimalGates ?? new TreasuryDecimalGates(
                false, false, false, false, false, false);
            var decision = TreasuryDecimalMigrationPlan.Evaluate(
                analysis, gates);
            Add(analysis.Verdict switch
                {
                    TreasuryDecimalVerdict.ExactNoChange =>
                        ShadowGuardSeverity.Info,
                    TreasuryDecimalVerdict.ExplainedRoundingDelta =>
                        ShadowGuardSeverity.Warning,
                    _ => ShadowGuardSeverity.Blocker,
                },
                "DECIMAL-ANALYSIS",
                "تحليل decimal لمبالغ حركات اللقطة: "
                + string.Join(" ", analysis.ReasonsArabic)
                + " بوابة الصفوف غير الرقمية لم تُشغَّل من الشاشة.");
            if (!decision.Allowed)
                Add(ShadowGuardSeverity.Info, "DECIMAL-GATES-CLOSED",
                    "تنفيذ ترحيل REAL→decimal غير مفتوح (قرار سند/باشمهندس): "
                    + string.Join(" ", decision.BlockersArabic));

            var ordered = findings
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.Code, StringComparer.Ordinal)
                .ToList();
            return new ShadowGuardReport(
                ordered, analysis, decision,
                futureCount, negativeCustody.Count);
        }
    }
}
