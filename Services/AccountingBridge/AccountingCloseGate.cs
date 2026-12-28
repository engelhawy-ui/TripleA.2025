using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.DoubleEntry;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using SimpleAccountingAppNew.Services.InventoryAndPartners;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    /// <summary>
    /// بوابة ترحيل قيد واحدة تجمع الأسس الثلاثة: صحة القيد
    /// المزدوج، حالة الفترة (إقفال)، واعتماد صانع/مراجع. لا
    /// ترحيل بلا اعتماد شخص آخر، ولا ترحيل في فترة مقفلة،
    /// والمبدئية لقيود التسوية المعتمدة فقط. قرار فقط — الحفظ
    /// والفرض على مسارات الإدخال خطوة تفعيل لاحقة بقرار خارجي.
    /// </summary>
    public static class JournalPostingGate
    {
        public static IReadOnlyList<string> Evaluate(
            JournalEntry draft,
            ChartOfAccounts chart,
            AccountingPeriodState periodState,
            string creatorId,
            string approverId,
            UserRole approverRole,
            decimal? adminOnlyAboveAmount = null,
            bool isAdjustment = false)
        {
            var errors = new List<string>();
            errors.AddRange(JournalEntryLogic.Validate(draft, chart));
            if (draft is not null && draft.Status != JournalEntryStatus.Draft)
                errors.Add("لا يُرحَّل إلا قيد مسودة.");

            var approval = MovementApprovalLogic.CanApprove(
                new ApprovalRequest(
                    creatorId, draft?.TotalDebit ?? 0m,
                    ApprovalState.Pending),
                approverId, approverRole, adminOnlyAboveAmount);
            errors.AddRange(approval.Errors);

            bool approvedAdjustment = isAdjustment && approval.IsValid;
            if (!PeriodClosingLogic.CanPost(periodState, approvedAdjustment)
                && draft is not null)
                errors.Add(PeriodClosingLogic.PostRejectionReason(
                    PeriodKey.FromDate(draft.Date), periodState,
                    approvedAdjustment));
            return errors;
        }
    }

    /// <summary>
    /// مدخلات تجميع مطابقة ما قبل الإقفال من مصادرها القائمة:
    /// مجاميع الأستاذ المساعد (عملاء/موردون) والجرد الفعلي وكشف
    /// البنك يمررها المستدعي من الشاشات/التقارير الحالية كما هي،
    /// بينما ميزان المراجعة والحسابات الرقابية والخزينة الدفترية
    /// تُشتق هنا من الدفتر الظلّي والرصيد الرسمي — فتُقارن
    /// المنظومتان ببعضهما لا المنظومة بنفسها.
    /// </summary>
    public sealed record CloseGateInput(
        PeriodKey Period,
        AccountingPeriodState State,
        AccountingPeriodState? PreviousState,
        decimal? TreasuryCountedBalance,
        decimal? BankStatementBalance,
        decimal ClientSubledgerTotal,
        decimal SupplierSubledgerTotal,
        decimal UnallocatedPaymentsTotal = 0m,
        int MissingAttachmentCount = 0);

    /// <summary>حصيلة بوابة الإقفال: مطابقة + قرار فترة + قيد إقفال مسودة عند النجاح.</summary>
    public sealed record CloseGateResult(
        PreCloseReconciliationResult Reconciliation,
        PeriodDecision Decision,
        JournalEntry? ClosingEntryDraft,
        IReadOnlyList<string> ClosingEntryErrorsArabic);

    public static class AccountingCloseGate
    {
        /// <summary>
        /// تجميع مطابقة ما قبل القفل وتقييم الإقفال النهائي.
        /// postedEntries قيود مرحّلة (ظلّية أو مستقبلية)،
        /// وdraftEntries مسودات الفترة المقصودة وحدها (المستدعي
        /// يمرر مجموعة الفترة؛ ما بعد نهايتها يُعدّ مستقبليًا).
        /// قيد الإقفال يُولَّد مسودة فقط عند سماح البوابة، واعتماده
        /// وترحيله يمران بـ JournalPostingGate كأي قيد.
        /// </summary>
        public static CloseGateResult Evaluate(
            CloseGateInput input,
            ChartOfAccounts chart,
            IEnumerable<TreasuryTransaction> treasuryMovements,
            IEnumerable<JournalEntry> postedEntries,
            IEnumerable<JournalEntry> draftEntries,
            string closingEntryId,
            string retainedEarningsCode = BridgeChart.RetainedEarningsCode)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(chart);
            var movements = treasuryMovements.ToList();
            var posted = postedEntries.ToList();
            var drafts = draftEntries.ToList();
            DateTime periodEnd = input.Period.LastDay
                .ToDateTime(TimeOnly.MinValue);

            var trial = GeneralLedgerLogic.BuildTrialBalance(
                chart, posted, periodEnd);
            var breakdown = TreasuryBalanceService.GetBreakdown(
                movements.Where(m => m.Date.Date <= periodEnd));

            decimal ControlBalance(string code) =>
                GeneralLedgerLogic.BuildLedger(
                    chart, posted, code,
                    DateTime.MinValue.AddYears(2000), periodEnd)
                    .ClosingBalance;

            int duplicateReferences = posted.Concat(drafts)
                .Where(e => !string.IsNullOrWhiteSpace(e.Reference))
                .GroupBy(e => e.Reference!, StringComparer.Ordinal)
                .Count(g => g.Count() > 1);
            int futureDated = drafts.Count(
                e => e.Date.Date > periodEnd);
            int unpostedInPeriod = drafts.Count(e =>
                PeriodKey.FromDate(e.Date) == input.Period);
            int negativeCustody = breakdown.CustodyByPerson
                .Count(p => p.Value < 0m);

            var reconciliation = PreCloseReconciliationLogic.Evaluate(
                new PreCloseReconciliationInput(
                    TrialBalanceDebit: trial.TotalDebitBalances,
                    TrialBalanceCredit: trial.TotalCreditBalances,
                    TreasuryBookBalance: breakdown.Total,
                    TreasuryCountedBalance: input.TreasuryCountedBalance,
                    BankBookBalance: breakdown.Bank,
                    BankStatementBalance: input.BankStatementBalance,
                    ClientSubledgerTotal: input.ClientSubledgerTotal,
                    // رقابي العملاء أصل مدين: رصيده الموقّع كما هو.
                    ClientControlTotal: ControlBalance(
                        BridgeChart.ClientsCode),
                    SupplierSubledgerTotal: input.SupplierSubledgerTotal,
                    // رقابي الموردين التزام دائن: يُعرض موجبًا كالأستاذ المساعد.
                    SupplierControlTotal: -ControlBalance(
                        BridgeChart.SuppliersCode),
                    UnpostedDraftCount: unpostedInPeriod,
                    UnallocatedPaymentsTotal: input.UnallocatedPaymentsTotal,
                    DuplicateDocumentNumberCount: duplicateReferences,
                    FutureDatedEntryCount: futureDated,
                    NegativeCustodyCount: negativeCustody,
                    MissingAttachmentCount: input.MissingAttachmentCount));

            var decision = PeriodClosingLogic.EvaluateClose(
                input.Period, input.State, input.PreviousState,
                reconciliation.CanClose,
                reconciliation.FailedBlockerCount);

            JournalEntry? closingDraft = null;
            IReadOnlyList<string> closingErrors = Array.Empty<string>();
            if (decision.Allowed)
            {
                // غياب أرصدة إيراد/مصروف ليس فشل إقفال: فترة بلا
                // نتيجة تُقفل بلا قيد، والسبب يبقى معلنًا.
                FinancialStatementsLogic.TryBuildClosingEntry(
                    chart, posted, closingEntryId, periodEnd,
                    retainedEarningsCode,
                    out closingDraft, out closingErrors);
            }

            return new CloseGateResult(
                reconciliation, decision, closingDraft, closingErrors);
        }
    }
}
