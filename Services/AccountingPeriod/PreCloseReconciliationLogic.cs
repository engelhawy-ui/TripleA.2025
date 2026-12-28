
namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>خطورة فحص مطابقة: مانع يمنع القفل، تحذير لا يمنعه.</summary>
    public enum ReconciliationSeverity { Blocker, Warning, Info }

    /// <summary>نتيجة فحص مطابقة واحد.</summary>
    public sealed record ReconciliationCheck(
        string Code,
        string Title,
        ReconciliationSeverity Severity,
        bool Passed,
        bool Skipped,
        decimal? Difference,
        string Detail);

    /// <summary>
    /// مجاميع الفترة كما يجمعها المستدعي من القاعدة (خطوة الربط).
    /// القيم الاختيارية null تعني «غير منطبق» (لا حساب بنكي مثلًا)
    /// فتُتخطى بصراحة، لا تنجح صامتة.
    /// </summary>
    public sealed record PreCloseReconciliationInput(
        decimal TrialBalanceDebit,
        decimal TrialBalanceCredit,
        decimal TreasuryBookBalance,
        decimal? TreasuryCountedBalance,
        decimal? BankBookBalance,
        decimal? BankStatementBalance,
        decimal ClientSubledgerTotal,
        decimal ClientControlTotal,
        decimal SupplierSubledgerTotal,
        decimal SupplierControlTotal,
        int UnpostedDraftCount,
        decimal UnallocatedPaymentsTotal,
        int DuplicateDocumentNumberCount,
        int FutureDatedEntryCount,
        int NegativeCustodyCount = 0,
        int MissingAttachmentCount = 0);

    /// <summary>حصيلة المطابقة: القفل مسموح فقط بلا موانع فاشلة.</summary>
    public sealed record PreCloseReconciliationResult(
        IReadOnlyList<ReconciliationCheck> Checks,
        bool CanClose,
        int FailedBlockerCount,
        int FailedWarningCount);

    /// <summary>
    /// منطق مطابقة ما قبل قفل الفترة النقي: موانع
    /// (ميزان مراجعة، خزينة، بنك، أستاذ مساعد عملاء/موردين مقابل
    /// الحساب الرقابي، مسودات غير مرحّلة، أرقام مستندات مكررة،
    /// قيود مستقبلية التاريخ) وتحذيرات (عهد سالبة، مرفقات ناقصة،
    /// مدفوعات غير موزعة). سماحية قرش واحد لفروق التقريب.
    /// لا يقرأ قاعدة ولا يعدّل شيئًا — تجميع المجاميع خطوة ربط.
    /// </summary>
    public static class PreCloseReconciliationLogic
    {
        public const decimal Tolerance = 0.01m;

        public static PreCloseReconciliationResult Evaluate(
            PreCloseReconciliationInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var checks = new List<ReconciliationCheck>
            {
                Money("TRIAL-BALANCE", "ميزان المراجعة (مدين = دائن)",
                    ReconciliationSeverity.Blocker,
                    input.TrialBalanceDebit, input.TrialBalanceCredit),
                Money("TREASURY", "الخزينة (دفتري مقابل الجرد الفعلي)",
                    ReconciliationSeverity.Blocker,
                    input.TreasuryBookBalance, input.TreasuryCountedBalance),
                Money("BANK", "البنك (دفتري مقابل كشف الحساب)",
                    ReconciliationSeverity.Blocker,
                    input.BankBookBalance, input.BankStatementBalance),
                Money("CLIENT-SUBLEDGER", "أستاذ العملاء المساعد مقابل الرقابي",
                    ReconciliationSeverity.Blocker,
                    input.ClientSubledgerTotal, input.ClientControlTotal),
                Money("SUPPLIER-SUBLEDGER", "أستاذ الموردين المساعد مقابل الرقابي",
                    ReconciliationSeverity.Blocker,
                    input.SupplierSubledgerTotal, input.SupplierControlTotal),
                Count("UNPOSTED-DRAFTS", "مسودات غير مرحّلة داخل الفترة",
                    ReconciliationSeverity.Blocker, input.UnpostedDraftCount),
                Count("DUPLICATE-DOCS", "أرقام مستندات مكررة",
                    ReconciliationSeverity.Blocker,
                    input.DuplicateDocumentNumberCount),
                Count("FUTURE-DATED", "قيود بتاريخ بعد نهاية الفترة",
                    ReconciliationSeverity.Blocker, input.FutureDatedEntryCount),
                Unallocated(input.UnallocatedPaymentsTotal),
                Count("NEGATIVE-CUSTODY", "عهد سالبة تحتاج تفسيرًا",
                    ReconciliationSeverity.Warning, input.NegativeCustodyCount),
                Count("MISSING-ATTACHMENTS", "مستندات بلا مرفق",
                    ReconciliationSeverity.Warning, input.MissingAttachmentCount),
            };

            int blockers = 0, warnings = 0;
            foreach (ReconciliationCheck c in checks)
            {
                if (c.Passed || c.Skipped) continue;
                if (c.Severity == ReconciliationSeverity.Blocker) blockers++;
                else if (c.Severity == ReconciliationSeverity.Warning) warnings++;
            }
            return new PreCloseReconciliationResult(
                checks, blockers == 0, blockers, warnings);
        }

        private static ReconciliationCheck Money(
            string code, string title, ReconciliationSeverity severity,
            decimal? left, decimal? right)
        {
            if (!left.HasValue || !right.HasValue)
                return new ReconciliationCheck(code, title,
                    ReconciliationSeverity.Info, false, true, null,
                    "غير منطبق — لا بيانات لهذا الفحص.");
            decimal diff = Round(left.Value - right.Value);
            bool passed = Math.Abs(diff) <= Tolerance;
            return new ReconciliationCheck(code, title, severity, passed,
                false, diff,
                passed ? "متطابق." : $"فرق {diff:0.00} يحتاج تسوية قبل القفل.");
        }

        private static ReconciliationCheck Count(
            string code, string title, ReconciliationSeverity severity, int count)
        {
            if (count < 0)
                return new ReconciliationCheck(code, title, severity, false,
                    false, count, "عدد سالب غير منطقي — بيانات التجميع مشكوك فيها.");
            return new ReconciliationCheck(code, title, severity, count == 0,
                false, count,
                count == 0 ? "لا شيء." : $"يوجد {count} — يُعالج قبل القفل.");
        }

        private static ReconciliationCheck Unallocated(decimal total)
        {
            decimal diff = Round(total);
            bool passed = Math.Abs(diff) <= Tolerance;
            return new ReconciliationCheck(
                "UNALLOCATED-PAYMENTS", "مدفوعات غير موزعة على مستندات",
                ReconciliationSeverity.Warning, passed, false, diff,
                passed ? "لا شيء."
                       : $"مبلغ {diff:0.00} غير موزع — وزّعه أو وثّق سببه.");
        }

        private static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
