using SimpleAccountingAppNew.Services.DoubleEntry;
using SimpleAccountingAppNew.Services.InventoryAndPartners;

namespace SimpleAccountingAppNew.Services.AccountingBridge
{
    /// <summary>
    /// حصيلة جسر مخزن→قيد: إما مسودة قيد متوازنة، أو «لا قيد»
    /// بسبب صريح (تحويل داخلي/قيمة صفرية)، أو أخطاء تحقق.
    /// </summary>
    public sealed record WarehouseJournalResult(
        JournalEntry? DraftEntry,
        string? NoEntryReasonArabic,
        IReadOnlyList<string> ErrorsArabic)
    {
        public bool HasEntry => DraftEntry is not null;
        public bool IsValid => ErrorsArabic.Count == 0;
    }

    /// <summary>
    /// ربط منطق المخزن (متوسط تكلفة مرجح) بالقيد المزدوج:
    /// الوارد مدين مخزون 1106 مقابل دائن يختاره المستدعي صراحة
    /// (موردون 2101 آجلًا أو خزينة 1101 نقدًا — قرار لا يُخمَّن)،
    /// والمنصرف مدين مقابل صريح (مواد مواقع 5104 عادة) مقابل
    /// دائن مخزون بقيمة الحركة نفسها من WarehouseLogic، فلا
    /// يتغير رقم مخزن ولا يُعاد حساب تكلفة هنا. التحويل بين
    /// مخزنين لا قيد له في حساب مخزون موحّد وقيمته الإجمالية
    /// ثابتة بالتصميم. المسودة تمر باعتماد MovementApprovalLogic
    /// وبوابة الفترة كأي قيد قبل أي ترحيل مستقبلي.
    /// </summary>
    public static class WarehouseJournalBridge
    {
        public static WarehouseJournalResult BuildDraft(
            string entryId,
            DateTime date,
            string description,
            StockMovementKind kind,
            StockMovementResult movement,
            ChartOfAccounts chart,
            string? counterpartCode,
            string? projectRef = null,
            string inventoryCode = BridgeChart.InventoryCode)
        {
            ArgumentNullException.ThrowIfNull(movement);
            ArgumentNullException.ThrowIfNull(chart);

            if (!movement.IsValid)
                return new WarehouseJournalResult(
                    null, null, movement.Validation.Errors);

            if (kind is StockMovementKind.TransferOut
                or StockMovementKind.TransferIn)
                return new WarehouseJournalResult(null,
                    "تحويل بين مخزنين داخل حساب مخزون موحّد — القيمة الإجمالية ثابتة ولا قيد. حساب لكل مخزن قرار لاحق.",
                    Array.Empty<string>());

            if (movement.MovementValue == 0m)
                return new WarehouseJournalResult(null,
                    "قيمة الحركة صفر (وارد بلا تكلفة مثلًا) — لا قيد صفري؛ تُوثَّق الحركة مخزنيًا ويُقرَّر تقييمها.",
                    Array.Empty<string>());

            if (string.IsNullOrWhiteSpace(counterpartCode))
                return new WarehouseJournalResult(null, null, new[]
                {
                    "المقابل المحاسبي لحركة المخزن غير مقرَّر (موردون/خزينة/مصروف) — لا يُخمَّن."
                });

            bool inbound = kind is StockMovementKind.Opening
                or StockMovementKind.Receipt
                or StockMovementKind.AdjustmentIncrease;
            string debitCode = inbound ? inventoryCode : counterpartCode;
            string creditCode = inbound ? counterpartCode : inventoryCode;

            var draft = new JournalEntry(
                entryId, date, description,
                new[]
                {
                    JournalLine.DebitLine(debitCode,
                        movement.MovementValue, null, projectRef),
                    JournalLine.CreditLine(creditCode,
                        movement.MovementValue, null, projectRef),
                });

            var errors = JournalEntryLogic.Validate(draft, chart);
            return errors.Count > 0
                ? new WarehouseJournalResult(null, null, errors)
                : new WarehouseJournalResult(
                    draft, null, Array.Empty<string>());
        }

        /// <summary>
        /// فرق جرد المخزن مقابل رصيد حساب المخزون في الدفتر:
        /// موجب = الدفتر أقل من قيمة المخزن الفعلية. فرق يُعلن
        /// للمطابقة ولا يُسوّى بقيد تلقائي — التسوية حركة مخزن
        /// معتمدة تمر بالجسر أعلاه.
        /// </summary>
        public static decimal InventoryControlDifference(
            IEnumerable<StockPosition> positions,
            ChartOfAccounts chart,
            IEnumerable<JournalEntry> postedEntries,
            DateTime asOf,
            string inventoryCode = BridgeChart.InventoryCode)
        {
            decimal stockValue = WarehouseLogic.TotalValue(positions);
            decimal ledgerBalance = GeneralLedgerLogic.BuildLedger(
                chart, postedEntries, inventoryCode,
                DateTime.MinValue.AddYears(2000), asOf).ClosingBalance;
            return stockValue - ledgerBalance;
        }
    }
}
