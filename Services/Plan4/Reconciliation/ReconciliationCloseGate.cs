using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Reconciliation
{
    /// <summary>
    /// بوابة منع الإقفال قبل التسوية: الفترة لا تُقفل من جهة
    /// البنك والخزينة والعهد إلا إذا كان كل نطاق مطلوب مصرّحًا
    /// به ومُسوَّى فعلًا عن الفترة نفسها — دليل حاضر، بلا حركة
    /// غير مطابقة أو غامضة أو خارج الفترة، ورصيد إقفال مُتحقق
    /// منه بلا فرق. الصمت ليس تسوية: نطاق مطلوب بلا نتيجة، أو
    /// قائمة مطلوبة فارغة، أو فترة خالية بلا تأكيد صريح، كلها
    /// موانع. لا تجاوز ولا استثناء في هذه البوابة؛ الحسم اليدوي
    /// الموثق داخل التسوية نفسها هو الطريق الوحيد للغموض.
    /// </summary>
    public static class ReconciliationCloseGate
    {
        public static ReconciliationCloseDecision Evaluate(
            DateOnly periodFrom,
            DateOnly periodTo,
            IReadOnlyList<ReconciliationScope> requiredScopes,
            IReadOnlyList<ScopeReconciliationResult> results)
        {
            ArgumentNullException.ThrowIfNull(requiredScopes);
            ArgumentNullException.ThrowIfNull(results);
            var blockers = new List<ReconciliationCloseBlocker>();

            if (periodFrom > periodTo)
            {
                blockers.Add(new ReconciliationCloseBlocker(
                    "INVALID-PERIOD", null,
                    "فترة الإقفال غير صالحة — بدايتها بعد نهايتها."));
                return new ReconciliationCloseDecision(false, blockers);
            }

            if (requiredScopes.Count == 0)
                blockers.Add(new ReconciliationCloseBlocker(
                    "NO-REQUIRED-SCOPES", null,
                    "لم تُصرَّح نطاقات تسوية مطلوبة (بنك/خزينة/عهد) — " +
                    "لا إقفال بلا تصريح صريح بما يجب تسويته."));

            var required = new List<ReconciliationScope>();
            var requiredKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (ReconciliationScope raw in requiredScopes)
            {
                ReconciliationScope scope =
                    DeterministicReconciliationLogic.NormalizeScope(raw);
                if (!requiredKeys.Add(Key(scope)))
                    blockers.Add(new ReconciliationCloseBlocker(
                        "DUPLICATE-REQUIRED-SCOPE", scope,
                        $"النطاق {scope.LabelArabic} مطلوب أكثر من مرة."));
                else
                    required.Add(scope);
            }

            var resultsByKey =
                new Dictionary<string, ScopeReconciliationResult>(
                    StringComparer.Ordinal);
            foreach (ScopeReconciliationResult result in results)
            {
                ArgumentNullException.ThrowIfNull(result);
                ReconciliationScope scope =
                    DeterministicReconciliationLogic.NormalizeScope(result.Scope);
                if (!requiredKeys.Contains(Key(scope)))
                    continue; // نتيجة زائدة عن المطلوب لا تمنع ولا تُغني.
                if (!resultsByKey.TryAdd(Key(scope), result))
                    blockers.Add(new ReconciliationCloseBlocker(
                        "DUPLICATE-RESULT", scope,
                        $"أكثر من نتيجة تسوية للنطاق {scope.LabelArabic} — " +
                        "حدّد النتيجة المعتمدة قبل الإقفال."));
            }

            foreach (ReconciliationScope scope in required
                         .OrderBy(s => (int)s.Kind)
                         .ThenBy(s => s.ScopeId, StringComparer.Ordinal))
            {
                if (!resultsByKey.TryGetValue(Key(scope), out var result))
                {
                    blockers.Add(new ReconciliationCloseBlocker(
                        "MISSING-RECONCILIATION", scope,
                        $"{scope.LabelArabic} غير مُسوَّى عن الفترة — " +
                        "لا إقفال قبل تسويته."));
                    continue;
                }
                EvaluateScope(periodFrom, periodTo, scope, result, blockers);
            }

            return new ReconciliationCloseDecision(
                blockers.Count == 0, blockers);
        }

        private static void EvaluateScope(
            DateOnly periodFrom,
            DateOnly periodTo,
            ReconciliationScope scope,
            ScopeReconciliationResult result,
            List<ReconciliationCloseBlocker> blockers)
        {
            string label = scope.LabelArabic;

            if (result.PeriodFrom != periodFrom || result.PeriodTo != periodTo)
                blockers.Add(new ReconciliationCloseBlocker(
                    "PERIOD-MISMATCH", scope,
                    $"تسوية {label} عن فترة مختلفة " +
                    $"({result.PeriodFrom:yyyy-MM-dd} إلى {result.PeriodTo:yyyy-MM-dd}) " +
                    "عن فترة الإقفال."));

            if (!result.ExternalEvidencePresent)
                blockers.Add(new ReconciliationCloseBlocker(
                    "MISSING-EVIDENCE", scope,
                    scope.Kind switch
                    {
                        ReconciliationScopeKind.Bank =>
                            $"كشف {label} غير مستورد بعد — لا إقفال قبل المطابقة البنكية.",
                        ReconciliationScopeKind.Treasury =>
                            $"جرد {label} غير مسجل بعد — لا إقفال قبل مطابقة النقدية.",
                        _ =>
                            $"إقرار {label} ومستنداتها غير مسجلة بعد — " +
                            "لا إقفال قبل تسوية العهدة."
                    }));

            if (!result.HasEntries && !result.EmptyPeriodConfirmed)
                blockers.Add(new ReconciliationCloseBlocker(
                    "EMPTY-UNCONFIRMED", scope,
                    $"لا حركات في {label} عن الفترة — أكّد صراحة " +
                    "أنها فارغة قبل الإقفال، فالصمت لا يعني التسوية."));

            int outOfPeriod =
                result.UnmatchedExternal.Count(
                    u => u.Reason == UnmatchedReason.OutOfPeriod)
                + result.UnmatchedLedger.Count(
                    u => u.Reason == UnmatchedReason.OutOfPeriod);
            if (outOfPeriod > 0)
                blockers.Add(new ReconciliationCloseBlocker(
                    "OUT-OF-PERIOD", scope,
                    $"{outOfPeriod} حركة خارج الفترة داخل تسوية {label} — " +
                    "صحّح تجميع النطاق قبل الإقفال.",
                    outOfPeriod));

            int unmatchedExternal = result.UnmatchedExternal.Count(
                u => u.Reason != UnmatchedReason.OutOfPeriod);
            int unmatchedLedger = result.UnmatchedLedger.Count(
                u => u.Reason != UnmatchedReason.OutOfPeriod);
            if (unmatchedExternal > 0)
                blockers.Add(new ReconciliationCloseBlocker(
                    "UNMATCHED-EXTERNAL", scope,
                    $"{unmatchedExternal} حركة دليل غير مطابقة في {label} — " +
                    "سجّلها أو علّلها قبل الإقفال.",
                    unmatchedExternal, result.Difference));
            if (unmatchedLedger > 0)
                blockers.Add(new ReconciliationCloseBlocker(
                    "UNMATCHED-LEDGER", scope,
                    $"{unmatchedLedger} حركة دفتر غير مطابقة في {label} — " +
                    "تحقق من ظهورها في الدليل قبل الإقفال.",
                    unmatchedLedger, result.Difference));

            if (result.AmbiguousCount > 0)
                blockers.Add(new ReconciliationCloseBlocker(
                    "AMBIGUOUS-MATCHES", scope,
                    $"{result.AmbiguousCount} مطابقة غامضة متعادلة في {label} — " +
                    "احسمها يدويًا بسبب مكتوب قبل الإقفال.",
                    result.AmbiguousCount));

            if (!result.BalanceVerified)
                blockers.Add(new ReconciliationCloseBlocker(
                    "MISSING-BALANCE", scope,
                    $"رصيد افتتاح أو إقفال {label} غير مسجل — " +
                    "لا إقفال بلا تحقق من رصيد الإقفال."));
            else if ((result.ClosingVariance ?? 0m) != 0m)
                blockers.Add(new ReconciliationCloseBlocker(
                    "CLOSING-VARIANCE", scope,
                    $"فرق رصيد إقفال {label} عن المتوقع " +
                    result.ClosingVariance!.Value.ToString(
                        "0.00", CultureInfo.InvariantCulture) +
                    " — لا إقفال مع فرق رصيد.",
                    Amount: result.ClosingVariance.Value));

            if (scope.Kind != ReconciliationScopeKind.Bank
                && (result.DeclaredClosingBalance ?? 0m) < 0m)
                blockers.Add(new ReconciliationCloseBlocker(
                    scope.Kind == ReconciliationScopeKind.Treasury
                        ? "NEGATIVE-TREASURY"
                        : "NEGATIVE-CUSTODY",
                    scope,
                    scope.Kind == ReconciliationScopeKind.Treasury
                        ? $"النقدية المجرودة في {label} سالبة — " +
                          "مستحيل فعليًا، راجع الجرد قبل الإقفال."
                        : $"رصيد {label} المؤكد سالب — العهدة مصروفة " +
                          "بأكثر من المستلم، علّله وسوِّه قبل الإقفال.",
                    Amount: result.DeclaredClosingBalance));
        }

        private static string Key(ReconciliationScope scope) =>
            $"{(int)scope.Kind}|{scope.ScopeId}";
    }
}
