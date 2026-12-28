using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;

namespace SimpleAccountingAppNew.Services.Plan4.Procurement
{
    /// <summary>
    /// خطة 4 — مهمة 72: مشتريات تشغيلية بسلسلة واحدة
    /// طلب ← أمر ← استلام ← فاتورة ← دفع، فوق منطق
    /// ProcurementLogic القائم (انتقالات، استلام تراكمي،
    /// مطابقة ثلاثية بسماح صريح) وWarehouseLogic القائم
    /// (متوسط تكلفة مرجح)، مع دفتر مخزون إلحاقي وتسوية
    /// بنك محفوظة قابلة لإعادة التحقق.
    ///
    /// قواعد صارمة: التحويل من طلب لأمر ينسخ الأسطر فلا
    /// إعادة إدخال؛ الاستلام المقبول وحده يدخل المخزون؛
    /// الفاتورة المحجوبة بالمطابقة الثلاثية تُسجَّل ولا
    /// تُدفع ولا تستهلك كمية قابلة للفوترة؛ الدفع لا
    /// يتجاوز قابل الدفع المطابق ولا يُكرَّر بمعرّفه؛
    /// أساس تقييم المخزون (صافٍ بلا ضريبة أو شاملها)
    /// اختيار صريح عند الاستلام لا افتراض مخفي، ونسب
    /// الضريبة على الأسطر مدخلة كما هي بلا نسبة مخترعة.
    /// الحالة كلها قابلة للتسلسل JSON للحفظ الدائم عبر
    /// Plan4MetaJsonStore القائم، والتحميل يعيد التحقق
    /// (مراجع، دفعات، إعادة تشغيل دفتر المخزون) قبل قبولها.
    /// لا ترحيل GL ولا دفع بنكي فعلي هنا؛ الدفعة تنتج حركة
    /// دفتر مرشحة لتسوية البنك بإشارة سالبة ومرجعها.
    /// </summary>
    public enum InventoryCostBasis
    {
        /// <summary>تقييم المخزون بصافي السطر بعد الخصم بلا ضريبة.</summary>
        NetExcludingTax = 0,
        /// <summary>تقييم المخزون بإجمالي السطر شاملًا ضريبته المدخلة.</summary>
        GrossIncludingTax = 1
    }

    public enum SupplierInvoiceStatus
    {
        Blocked = 0,
        MatchedUnpaid = 1,
        PartiallyPaid = 2,
        Paid = 3
    }

    /// <summary>فاتورة مورد مسجلة ونتيجة مطابقتها الثلاثية.</summary>
    public sealed record SupplierInvoiceDocument(
        string Id,
        string PurchaseOrderId,
        string SupplierCode,
        DateOnly Date,
        IReadOnlyList<SupplierInvoiceLine> Lines,
        SupplierInvoiceStatus Status,
        decimal InvoiceTotal,
        decimal PayableAmount,
        IReadOnlyList<string> MatchIssues);

    /// <summary>دفعة واحدة على فاتورة مطابقة؛ مرجعها مرجع التسوية.</summary>
    public sealed record SupplierPaymentRecord(
        string Id,
        string InvoiceId,
        DateOnly Date,
        decimal Amount,
        string Method,
        string? Reference = null,
        string? BankScopeId = null);

    /// <summary>
    /// سطر دفتر مخزون إلحاقي: الحركة وقيمتها والرصيد بعدها
    /// كميةً وقيمةً، ومستند مصدرها. الرصيد مشتق بإعادة
    /// التشغيل ويُتحقق منه عند التحميل، فلا رصيد مخزن
    /// يختلف عن حركاته صامتًا.
    /// </summary>
    public sealed record InventoryLedgerEntry(
        string Id,
        DateOnly Date,
        string WarehouseCode,
        string ItemCode,
        StockMovementKind Kind,
        decimal Quantity,
        decimal UnitCostApplied,
        decimal MovementValue,
        decimal BalanceQuantity,
        decimal BalanceValue,
        string SourceDocumentRef,
        string? Note = null);

    /// <summary>
    /// لقطة تسوية بنك محفوظة: مدخلاتها كاملة ونتيجتها
    /// وبصمة SHA-256 لمدخلاتها وخياراتها، فإعادة الحساب
    /// عند التحميل تكشف أي تعديل لاحق على المحفوظ.
    /// </summary>
    public sealed record BankReconciliationSavedSnapshot(
        string Id,
        DateTime SavedAtUtc,
        string SavedBy,
        ReconciliationScope Scope,
        DateOnly PeriodFrom,
        DateOnly PeriodTo,
        decimal? OpeningBalance,
        decimal? DeclaredClosingBalance,
        bool ExternalEvidencePresent,
        bool EmptyPeriodConfirmed,
        IReadOnlyList<ReconciliationEntry> LedgerEntries,
        IReadOnlyList<ReconciliationEntry> ExternalEntries,
        IReadOnlyList<ManualReconciliationPair> ManualPairs,
        ReconciliationOptions Options,
        string Fingerprint,
        bool IsReconciled,
        decimal Difference,
        decimal? ClosingVariance,
        IReadOnlyList<string> MatchPairKeys,
        IReadOnlyList<string> UnmatchedExternalIds,
        IReadOnlyList<string> UnmatchedLedgerIds);

    /// <summary>حالة السلسلة كاملة بشكل قابل للحفظ JSON.</summary>
    public sealed record ProcurementChainState(
        IReadOnlyList<PurchaseRequisition> Requisitions,
        IReadOnlyList<PurchaseOrder> Orders,
        IReadOnlyList<GoodsReceipt> Receipts,
        IReadOnlyList<SupplierInvoiceDocument> Invoices,
        IReadOnlyList<SupplierPaymentRecord> Payments,
        IReadOnlyList<InventoryLedgerEntry> InventoryLedger,
        IReadOnlyList<BankReconciliationSavedSnapshot>
            BankReconciliations)
    {
        public static ProcurementChainState Empty => new(
            Array.Empty<PurchaseRequisition>(),
            Array.Empty<PurchaseOrder>(),
            Array.Empty<GoodsReceipt>(),
            Array.Empty<SupplierInvoiceDocument>(),
            Array.Empty<SupplierPaymentRecord>(),
            Array.Empty<InventoryLedgerEntry>(),
            Array.Empty<BankReconciliationSavedSnapshot>());
    }

    public sealed class ProcurementChain
    {
        private readonly List<PurchaseRequisition> _requisitions;
        private readonly List<PurchaseOrder> _orders;
        private readonly List<GoodsReceipt> _receipts;
        private readonly List<SupplierInvoiceDocument> _invoices;
        private readonly List<SupplierPaymentRecord> _payments;
        private readonly List<InventoryLedgerEntry> _ledger;
        private readonly List<BankReconciliationSavedSnapshot> _bank;

        public ProcurementChain() : this(ProcurementChainState.Empty)
        {
        }

        public ProcurementChain(ProcurementChainState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            _requisitions = Copy(state.Requisitions);
            _orders = Copy(state.Orders);
            _receipts = Copy(state.Receipts);
            _invoices = Copy(state.Invoices);
            _payments = Copy(state.Payments);
            _ledger = Copy(state.InventoryLedger);
            _bank = Copy(state.BankReconciliations);
            var errors = ValidateState();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "حالة سلسلة المشتريات غير صالحة: "
                    + string.Join(" ", errors));
        }

        public IReadOnlyList<PurchaseRequisition> Requisitions =>
            _requisitions.ToList();
        public IReadOnlyList<PurchaseOrder> Orders => _orders.ToList();
        public IReadOnlyList<GoodsReceipt> Receipts =>
            _receipts.ToList();
        public IReadOnlyList<SupplierInvoiceDocument> Invoices =>
            _invoices.ToList();
        public IReadOnlyList<SupplierPaymentRecord> Payments =>
            _payments.ToList();
        public IReadOnlyList<InventoryLedgerEntry> InventoryLedger =>
            _ledger.ToList();
        public IReadOnlyList<BankReconciliationSavedSnapshot>
            BankReconciliations => _bank.ToList();

        public ProcurementChainState ExportState() => new(
            Requisitions, Orders, Receipts, Invoices, Payments,
            InventoryLedger, BankReconciliations);

        public string SerializeState() =>
            JsonSerializer.Serialize(ExportState());

        /// <summary>
        /// تحميل حالة محفوظة مع إعادة تحقق كاملة؛ الفاسدة
        /// تُرفض بأسبابها ولا تُصلح صامتًا ولا تُستبدل بفارغة.
        /// </summary>
        public static bool TryDeserializeState(
            string? json, out ProcurementChain? chain,
            out IReadOnlyList<string> errors)
        {
            chain = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                errors = new[] { "لا حالة مشتريات محفوظة بعد." };
                return false;
            }
            try
            {
                var state = JsonSerializer
                    .Deserialize<ProcurementChainState>(json);
                if (state == null)
                {
                    errors = new[] { "حالة المشتريات المحفوظة فارغة." };
                    return false;
                }
                chain = new ProcurementChain(state);
                errors = Array.Empty<string>();
                return true;
            }
            catch (Exception ex) when (
                ex is JsonException or InvalidOperationException)
            {
                errors = new[]
                {
                    "حالة المشتريات المحفوظة غير قابلة للاعتماد: "
                    + ex.Message
                };
                return false;
            }
        }

        // ---------- طلب ← أمر ----------

        public OfficeValidation AddRequisition(
            PurchaseRequisition requisition)
        {
            if (requisition == null)
                return OfficeValidation.Fail("طلب الشراء غير موجود.");
            var validation =
                ProcurementLogic.ValidateRequisition(requisition);
            if (!validation.IsValid) return validation;
            if (_requisitions.Any(r => Same(r.Id, requisition.Id)))
                return OfficeValidation.Fail(
                    $"طلب شراء مكرر المعرّف: {requisition.Id}.");
            _requisitions.Add(requisition);
            return OfficeValidation.Ok();
        }

        public (OfficeValidation, PurchaseRequisition?)
            TransitionRequisition(
                string requisitionId,
                PurchaseRequisitionStatus target)
        {
            int index = _requisitions.FindIndex(
                r => Same(r.Id, requisitionId));
            if (index < 0)
                return (OfficeValidation.Fail(
                    $"طلب الشراء {requisitionId} غير موجود."), null);
            var (validation, updated) =
                ProcurementLogic.TransitionRequisition(
                    _requisitions[index], target);
            if (validation.IsValid) _requisitions[index] = updated;
            return (validation, updated);
        }

        /// <summary>
        /// تحويل طلب معتمد إلى أمر شراء بنسخ أسطره كما هي؛
        /// المورد ورقم الأمر وتاريخه وحدهم مدخلات جديدة.
        /// </summary>
        public (OfficeValidation, PurchaseOrder?)
            ConvertRequisitionToOrder(
                string requisitionId, string orderId,
                string supplierCode, DateOnly orderDate)
        {
            int index = _requisitions.FindIndex(
                r => Same(r.Id, requisitionId));
            if (index < 0)
                return (OfficeValidation.Fail(
                    $"طلب الشراء {requisitionId} غير موجود."), null);
            var requisition = _requisitions[index];
            if (requisition.Status
                != PurchaseRequisitionStatus.Approved)
                return (OfficeValidation.Fail(
                    "لا يُحوَّل إلى أمر إلا طلب معتمد، وحالته "
                    + requisition.Status + "."), null);
            if (_orders.Any(o => Same(o.Id, orderId)))
                return (OfficeValidation.Fail(
                    $"أمر شراء مكرر المعرّف: {orderId}."), null);

            var order = new PurchaseOrder(
                orderId?.Trim() ?? string.Empty,
                supplierCode?.Trim() ?? string.Empty,
                orderDate, requisition.Lines.ToList(),
                PurchaseOrderStatus.Draft, requisition.Id);
            var validation = ProcurementLogic.ValidateOrder(order);
            if (!validation.IsValid) return (validation, null);

            var (transition, converted) =
                ProcurementLogic.TransitionRequisition(
                    requisition,
                    PurchaseRequisitionStatus.ConvertedToOrder);
            if (!transition.IsValid) return (transition, null);
            _requisitions[index] = converted;
            _orders.Add(order);
            return (OfficeValidation.Ok(), order);
        }

        public (OfficeValidation, PurchaseOrder?) TransitionOrder(
            string orderId, PurchaseOrderStatus target)
        {
            int index = _orders.FindIndex(o => Same(o.Id, orderId));
            if (index < 0)
                return (OfficeValidation.Fail(
                    $"أمر الشراء {orderId} غير موجود."), null);
            bool hasReceipts = _receipts.Any(
                r => Same(r.PurchaseOrderId, orderId));
            var (validation, updated) =
                ProcurementLogic.TransitionOrder(
                    _orders[index], target, hasReceipts);
            if (validation.IsValid) _orders[index] = updated;
            return (validation, updated);
        }

        // ---------- استلام ← دفتر مخزون ----------

        public IReadOnlyDictionary<string, decimal>
            AcceptedCumulative(string orderId) => _receipts
                .Where(r => Same(r.PurchaseOrderId, orderId))
                .SelectMany(r => r.Lines)
                .GroupBy(l => l.ItemCode, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(l => l.AcceptedQuantity),
                    StringComparer.Ordinal);

        /// <summary>
        /// استلام مقابل أمر معتمد: المقبول يدخل دفتر المخزون
        /// في مخزن مصرّح وبأساس تقييم مصرّح، والمرفوض لا
        /// يدخل. العملية ذرّية: أي خطأ يترك السلسلة كما هي.
        /// </summary>
        public (OfficeValidation, IReadOnlyList<InventoryLedgerEntry>)
            Receive(
                GoodsReceipt receipt, string warehouseCode,
                InventoryCostBasis costBasis,
                decimal overReceiptTolerancePercent = 0m)
        {
            var none = Array.Empty<InventoryLedgerEntry>();
            if (receipt == null)
                return (OfficeValidation.Fail("الاستلام غير موجود."),
                    none);
            if (string.IsNullOrWhiteSpace(receipt.Id))
                return (OfficeValidation.Fail(
                    "الاستلام بلا معرّف."), none);
            if (_receipts.Any(r => Same(r.Id, receipt.Id)))
                return (OfficeValidation.Fail(
                    $"استلام مكرر المعرّف: {receipt.Id}."), none);
            if (string.IsNullOrWhiteSpace(warehouseCode))
                return (OfficeValidation.Fail(
                    "مخزن الاستلام مطلوب صراحة."), none);
            if (!Enum.IsDefined(costBasis))
                return (OfficeValidation.Fail(
                    "أساس تقييم المخزون غير معروف."), none);
            int orderIndex = _orders.FindIndex(
                o => Same(o.Id, receipt.PurchaseOrderId));
            if (orderIndex < 0)
                return (OfficeValidation.Fail(
                    $"أمر الشراء {receipt.PurchaseOrderId} "
                    + "غير موجود."), none);
            var order = _orders[orderIndex];
            if (receipt.Date < order.Date)
                return (OfficeValidation.Fail(
                    "تاريخ الاستلام قبل تاريخ أمر الشراء."), none);

            var validation = ProcurementLogic.ValidateReceipt(
                order, receipt, AcceptedCumulative(order.Id),
                overReceiptTolerancePercent);
            if (!validation.IsValid) return (validation, none);

            string warehouse = warehouseCode.Trim();
            var positions = Positions().ToDictionary(
                p => (p.WarehouseCode, p.ItemCode),
                p => p.Position);
            var entries = new List<InventoryLedgerEntry>();
            foreach (var line in receipt.Lines
                         .Where(l => l.AcceptedQuantity > 0m))
            {
                var orderLine = order.Lines.Single(
                    l => Same(l.ItemCode, line.ItemCode));
                decimal basisTotal =
                    costBasis == InventoryCostBasis.GrossIncludingTax
                        ? orderLine.Total
                        : orderLine.Net;
                decimal unitCost = orderLine.Quantity == 0m
                    ? 0m
                    : basisTotal / orderLine.Quantity;
                var key = (warehouse, line.ItemCode);
                var before = positions.TryGetValue(key, out var found)
                    ? found
                    : StockPosition.Empty;
                var applied = WarehouseLogic.Apply(
                    before,
                    new StockMovementInput(
                        StockMovementKind.Receipt,
                        line.AcceptedQuantity, unitCost));
                if (!applied.IsValid)
                    return (OfficeValidation.From(
                        applied.Validation.Errors), none);
                positions[key] = applied.Position;
                entries.Add(new InventoryLedgerEntry(
                    $"{receipt.Id}:{line.ItemCode}",
                    receipt.Date, warehouse, line.ItemCode,
                    StockMovementKind.Receipt,
                    line.AcceptedQuantity, unitCost,
                    applied.MovementValue,
                    applied.Position.Quantity,
                    applied.Position.Value,
                    receipt.Id,
                    "استلام مقبول من أمر الشراء " + order.Id));
            }
            if (entries.Any(e => _ledger.Any(
                    x => Same(x.Id, e.Id))))
                return (OfficeValidation.Fail(
                    "معرّف حركة مخزون مكرر من هذا الاستلام."), none);

            _receipts.Add(receipt);
            _ledger.AddRange(entries);
            _orders[orderIndex] = order with
            {
                Status = ProcurementLogic.DeriveReceiptStatus(
                    order, AcceptedCumulative(order.Id))
            };
            return (OfficeValidation.Ok(), entries);
        }

        /// <summary>صرف مخزون بمتوسط التكلفة إلى مصدر مصرّح.</summary>
        public (OfficeValidation, InventoryLedgerEntry?) IssueStock(
            string entryId, DateOnly date, string warehouseCode,
            string itemCode, decimal quantity, string sourceRef,
            string? note = null)
        {
            if (string.IsNullOrWhiteSpace(entryId)
                || _ledger.Any(e => Same(e.Id, entryId)))
                return (OfficeValidation.Fail(
                    "معرّف حركة المخزون فارغ أو مكرر."), null);
            if (string.IsNullOrWhiteSpace(warehouseCode)
                || string.IsNullOrWhiteSpace(itemCode)
                || string.IsNullOrWhiteSpace(sourceRef))
                return (OfficeValidation.Fail(
                    "المخزن والصنف ومصدر الصرف مطلوبة صراحة."), null);
            var before = Position(warehouseCode, itemCode);
            var applied = WarehouseLogic.Apply(
                before,
                new StockMovementInput(
                    StockMovementKind.Issue, quantity));
            if (!applied.IsValid)
                return (OfficeValidation.From(
                    applied.Validation.Errors), null);
            var entry = new InventoryLedgerEntry(
                entryId.Trim(), date, warehouseCode.Trim(),
                itemCode.Trim(), StockMovementKind.Issue, quantity,
                applied.UnitCostApplied, applied.MovementValue,
                applied.Position.Quantity, applied.Position.Value,
                sourceRef.Trim(),
                string.IsNullOrWhiteSpace(note) ? null : note.Trim());
            _ledger.Add(entry);
            return (OfficeValidation.Ok(), entry);
        }

        public StockPosition Position(
            string warehouseCode, string itemCode)
        {
            var last = _ledger.LastOrDefault(e =>
                Same(e.WarehouseCode, warehouseCode)
                && Same(e.ItemCode, itemCode));
            return last == null
                ? StockPosition.Empty
                : new StockPosition(
                    last.BalanceQuantity, last.BalanceValue);
        }

        public IReadOnlyList<(
            string WarehouseCode, string ItemCode,
            StockPosition Position)> Positions() => _ledger
            .GroupBy(e => (e.WarehouseCode, e.ItemCode))
            .Select(g =>
            {
                var last = g.Last();
                return (g.Key.WarehouseCode, g.Key.ItemCode,
                    new StockPosition(
                        last.BalanceQuantity, last.BalanceValue));
            })
            .OrderBy(p => p.WarehouseCode, StringComparer.Ordinal)
            .ThenBy(p => p.ItemCode, StringComparer.Ordinal)
            .ToList();

        // ---------- فاتورة ← دفع ----------

        public IReadOnlyDictionary<string, decimal>
            InvoicedCumulative(string orderId) => _invoices
                .Where(i => Same(i.PurchaseOrderId, orderId)
                    && i.Status != SupplierInvoiceStatus.Blocked)
                .SelectMany(i => i.Lines)
                .GroupBy(l => l.ItemCode, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key, g => g.Sum(l => l.Quantity),
                    StringComparer.Ordinal);

        /// <summary>
        /// تسجيل فاتورة مورد ومطابقتها ثلاثيًا بسماح صريح.
        /// المورد يُنسخ من الأمر. المحجوبة تُحفظ بأسبابها
        /// وقابل دفعها صفر؛ المطابقة تصبح قابلة للدفع
        /// بقيمتها ولا تُفوتر كميتها مرة ثانية.
        /// </summary>
        public (OfficeValidation, SupplierInvoiceDocument?)
            RegisterInvoice(
                string invoiceId, string orderId, DateOnly date,
                IReadOnlyList<SupplierInvoiceLine> lines,
                ThreeWayMatchTolerances tolerances)
        {
            if (string.IsNullOrWhiteSpace(invoiceId)
                || _invoices.Any(i => Same(i.Id, invoiceId)))
                return (OfficeValidation.Fail(
                    "معرّف الفاتورة فارغ أو مكرر."), null);
            var order = _orders.FirstOrDefault(
                o => Same(o.Id, orderId));
            if (order == null)
                return (OfficeValidation.Fail(
                    $"أمر الشراء {orderId} غير موجود."), null);
            if (order.Status is PurchaseOrderStatus.Draft
                or PurchaseOrderStatus.Cancelled)
                return (OfficeValidation.Fail(
                    "لا فاتورة على أمر مسودة أو ملغي."), null);
            if (lines == null || lines.Count == 0)
                return (OfficeValidation.Fail(
                    "فاتورة المورد بلا أسطر."), null);
            if (lines.Any(l => l == null
                    || string.IsNullOrWhiteSpace(l.ItemCode)
                    || l.TaxPercent < 0m || l.TaxPercent > 100m))
                return (OfficeValidation.Fail(
                    "سطر فاتورة بلا صنف أو بنسبة ضريبة خارج "
                    + "0–100؛ النسبة مدخلة ولا تُفترض."), null);

            var match = ProcurementLogic.MatchThreeWay(
                order, AcceptedCumulative(order.Id), lines,
                tolerances, InvoicedCumulative(order.Id));
            if (!match.Validation.IsValid)
                return (match.Validation, null);

            var issues = match.Lines
                .SelectMany(l => l.Issues.Select(
                    issue => l.ItemCode + ": " + issue))
                .ToList();
            var invoice = new SupplierInvoiceDocument(
                invoiceId.Trim(), order.Id, order.SupplierCode,
                date, lines.ToList(),
                match.IsMatched
                    ? SupplierInvoiceStatus.MatchedUnpaid
                    : SupplierInvoiceStatus.Blocked,
                match.InvoiceTotal,
                match.IsMatched ? match.PayableAmount : 0m,
                issues);
            _invoices.Add(invoice);
            return (OfficeValidation.Ok(), invoice);
        }

        public decimal PaidTotal(string invoiceId) =>
            OfficeMoney.Round2(_payments
                .Where(p => Same(p.InvoiceId, invoiceId))
                .Sum(p => p.Amount));

        public decimal Outstanding(string invoiceId)
        {
            var invoice = _invoices.FirstOrDefault(
                i => Same(i.Id, invoiceId));
            if (invoice == null
                || invoice.Status == SupplierInvoiceStatus.Blocked)
                return 0m;
            return OfficeMoney.Round2(
                invoice.PayableAmount - PaidTotal(invoiceId));
        }

        /// <summary>
        /// دفع كلي أو جزئي على فاتورة مطابقة، بلا تجاوز
        /// للمتبقي وبلا تكرار معرّف. ترجع أيضًا حركة دفتر
        /// مرشحة لتسوية البنك (سالبة، بمرجع الدفعة).
        /// </summary>
        public (OfficeValidation, SupplierPaymentRecord?,
            ReconciliationEntry?) PayInvoice(
                string paymentId, string invoiceId, DateOnly date,
                decimal amount, string method,
                string? reference = null, string? bankScopeId = null)
        {
            if (string.IsNullOrWhiteSpace(paymentId)
                || _payments.Any(p => Same(p.Id, paymentId)))
                return (OfficeValidation.Fail(
                    "معرّف الدفعة فارغ أو مكرر."), null, null);
            int index = _invoices.FindIndex(
                i => Same(i.Id, invoiceId));
            if (index < 0)
                return (OfficeValidation.Fail(
                    $"فاتورة المورد {invoiceId} غير موجودة."),
                    null, null);
            var invoice = _invoices[index];
            if (invoice.Status == SupplierInvoiceStatus.Blocked)
                return (OfficeValidation.Fail(
                    "الفاتورة محجوبة بالمطابقة الثلاثية فلا تُدفع: "
                    + string.Join(" ", invoice.MatchIssues)),
                    null, null);
            if (string.IsNullOrWhiteSpace(method))
                return (OfficeValidation.Fail(
                    "طريقة الدفع مطلوبة صراحة."), null, null);
            decimal rounded = OfficeMoney.Round2(amount);
            if (amount <= 0m || rounded != amount)
                return (OfficeValidation.Fail(
                    "مبلغ الدفعة موجب ومضبوط للقرش بلا تقريب صامت."),
                    null, null);
            decimal outstanding = Outstanding(invoiceId);
            if (amount > outstanding)
                return (OfficeValidation.Fail(
                    $"الدفعة {amount:0.00} تتجاوز متبقي الفاتورة "
                    + $"{outstanding:0.00}."), null, null);
            if (date < invoice.Date)
                return (OfficeValidation.Fail(
                    "تاريخ الدفعة قبل تاريخ الفاتورة."), null, null);

            var payment = new SupplierPaymentRecord(
                paymentId.Trim(), invoice.Id, date, amount,
                method.Trim(),
                string.IsNullOrWhiteSpace(reference)
                    ? null
                    : reference.Trim(),
                string.IsNullOrWhiteSpace(bankScopeId)
                    ? null
                    : bankScopeId.Trim());
            _payments.Add(payment);
            decimal paid = PaidTotal(invoice.Id);
            _invoices[index] = invoice with
            {
                Status = paid >= invoice.PayableAmount
                    ? SupplierInvoiceStatus.Paid
                    : SupplierInvoiceStatus.PartiallyPaid
            };
            var ledgerEntry = new ReconciliationEntry(
                payment.Id, payment.Date, -payment.Amount,
                payment.Reference,
                "دفع فاتورة مورد " + invoice.Id
                + " (" + invoice.SupplierCode + ")");
            return (OfficeValidation.Ok(), payment, ledgerEntry);
        }

        // ---------- تسوية بنك محفوظة ----------

        /// <summary>التقاط لقطة تسوية بنك من طلبها وخياراتها.</summary>
        public static BankReconciliationSavedSnapshot
            CaptureBankReconciliation(
                string snapshotId, string savedBy,
                DateTime savedAtUtc,
                ScopeReconciliationRequest request,
                ReconciliationOptions options)
        {
            if (string.IsNullOrWhiteSpace(snapshotId))
                throw new ArgumentException(
                    "معرّف لقطة التسوية مطلوب.", nameof(snapshotId));
            if (string.IsNullOrWhiteSpace(savedBy))
                throw new ArgumentException(
                    "حافظ لقطة التسوية مطلوب صراحة.", nameof(savedBy));
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (request.Scope.Kind != ReconciliationScopeKind.Bank)
                throw new ArgumentException(
                    "هذه اللقطة لتسوية بنك فقط؛ الخزينة والعهدة "
                    + "لهما نطاقاهما.", nameof(request));

            var result = DeterministicReconciliationLogic.Reconcile(
                request, options);
            return new BankReconciliationSavedSnapshot(
                snapshotId.Trim(), savedAtUtc, savedBy.Trim(),
                request.Scope, request.PeriodFrom, request.PeriodTo,
                request.OpeningBalance,
                request.DeclaredClosingBalance,
                request.ExternalEvidencePresent,
                request.EmptyPeriodConfirmed,
                request.LedgerEntries.ToList(),
                request.ExternalEntries.ToList(),
                (request.ManualPairs
                    ?? Array.Empty<ManualReconciliationPair>())
                    .ToList(),
                options,
                FingerprintOf(request, options),
                result.IsReconciled, result.Difference,
                result.ClosingVariance,
                result.Matches
                    .Select(m => m.External.Id + "|" + m.Ledger.Id)
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToList(),
                result.UnmatchedExternal
                    .Select(u => u.Entry.Id)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList(),
                result.UnmatchedLedger
                    .Select(u => u.Entry.Id)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList());
        }

        /// <summary>
        /// إعادة تحقق لقطة محفوظة: بصمة المدخلات ونتيجة
        /// إعادة الحساب يجب أن تطابقا المحفوظ حرفيًا.
        /// </summary>
        public static IReadOnlyList<string> VerifyBankReconciliation(
            BankReconciliationSavedSnapshot snapshot)
        {
            if (snapshot == null)
                return new[] { "لقطة التسوية غير موجودة." };
            var errors = new List<string>();
            var request = new ScopeReconciliationRequest(
                snapshot.Scope, snapshot.PeriodFrom,
                snapshot.PeriodTo, snapshot.LedgerEntries,
                snapshot.ExternalEntries,
                snapshot.ExternalEvidencePresent,
                snapshot.OpeningBalance,
                snapshot.DeclaredClosingBalance,
                snapshot.EmptyPeriodConfirmed,
                snapshot.ManualPairs);
            if (!string.Equals(
                    FingerprintOf(request, snapshot.Options),
                    snapshot.Fingerprint, StringComparison.Ordinal))
                errors.Add(
                    "بصمة مدخلات لقطة التسوية لا تطابق المحفوظ؛ "
                    + "اللقطة معدّلة بعد حفظها.");
            ScopeReconciliationResult result;
            try
            {
                result = DeterministicReconciliationLogic.Reconcile(
                    request, snapshot.Options);
            }
            catch (ArgumentException ex)
            {
                errors.Add("إعادة حساب التسوية فشلت: " + ex.Message);
                return errors;
            }
            if (result.IsReconciled != snapshot.IsReconciled
                || result.Difference != snapshot.Difference
                || result.ClosingVariance != snapshot.ClosingVariance)
                errors.Add(
                    "نتيجة إعادة حساب التسوية تختلف عن المحفوظة.");
            var pairs = result.Matches
                .Select(m => m.External.Id + "|" + m.Ledger.Id)
                .OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (!pairs.SequenceEqual(snapshot.MatchPairKeys))
                errors.Add("مطابقات التسوية المحفوظة تختلف عن إعادة الحساب.");
            if (!result.UnmatchedExternal.Select(u => u.Entry.Id)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(snapshot.UnmatchedExternalIds)
                || !result.UnmatchedLedger.Select(u => u.Entry.Id)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(snapshot.UnmatchedLedgerIds))
                errors.Add(
                    "غير المطابق في التسوية المحفوظة يختلف عن إعادة الحساب.");
            return errors;
        }

        public OfficeValidation SaveBankReconciliation(
            BankReconciliationSavedSnapshot snapshot)
        {
            if (snapshot == null)
                return OfficeValidation.Fail("لقطة التسوية غير موجودة.");
            if (_bank.Any(b => Same(b.Id, snapshot.Id)))
                return OfficeValidation.Fail(
                    $"لقطة تسوية مكررة المعرّف: {snapshot.Id}.");
            var errors = VerifyBankReconciliation(snapshot);
            if (errors.Count > 0)
                return OfficeValidation.From(errors);
            _bank.Add(snapshot);
            return OfficeValidation.Ok();
        }

        private static string FingerprintOf(
            ScopeReconciliationRequest request,
            ReconciliationOptions options)
        {
            // تطبيع قبل البصمة: غياب الحسم اليدوي (null)
            // وقائمته الفارغة معنى واحد، فلا تختلف بصمة
            // الالتقاط عن بصمة إعادة التحقق.
            var normalized = request with
            {
                LedgerEntries = request.LedgerEntries.ToList(),
                ExternalEntries = request.ExternalEntries.ToList(),
                ManualPairs = (request.ManualPairs
                    ?? Array.Empty<ManualReconciliationPair>())
                    .ToList()
            };
            string canonical = JsonSerializer.Serialize(
                new { Request = normalized, Options = options });
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(canonical));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        // ---------- تحقق الحالة المحمّلة ----------

        private IReadOnlyList<string> ValidateState()
        {
            var errors = new List<string>();
            void Unique<T>(
                IEnumerable<T> items, Func<T, string> id, string label)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in items)
                {
                    if (item == null)
                    {
                        errors.Add(label + ": عنصر فارغ.");
                        continue;
                    }
                    string key = (id(item) ?? string.Empty).Trim();
                    if (key.Length == 0 || !seen.Add(key))
                        errors.Add(
                            label + ": معرّف فارغ أو مكرر «"
                            + key + "».");
                }
            }
            Unique(_requisitions, r => r.Id, "طلبات الشراء");
            Unique(_orders, o => o.Id, "أوامر الشراء");
            Unique(_receipts, r => r.Id, "الاستلامات");
            Unique(_invoices, i => i.Id, "فواتير الموردين");
            Unique(_payments, p => p.Id, "الدفعات");
            Unique(_ledger, e => e.Id, "دفتر المخزون");
            Unique(_bank, b => b.Id, "لقطات تسوية البنك");
            if (errors.Count > 0) return errors;

            foreach (var order in _orders)
                if (order.RequisitionId != null
                    && !_requisitions.Any(
                        r => Same(r.Id, order.RequisitionId)))
                    errors.Add(
                        $"الأمر {order.Id} يشير لطلب غير موجود "
                        + order.RequisitionId + ".");
            foreach (var receipt in _receipts)
                if (!_orders.Any(
                        o => Same(o.Id, receipt.PurchaseOrderId)))
                    errors.Add(
                        $"الاستلام {receipt.Id} يشير لأمر غير موجود.");
            foreach (var invoice in _invoices)
            {
                var order = _orders.FirstOrDefault(
                    o => Same(o.Id, invoice.PurchaseOrderId));
                if (order == null)
                    errors.Add(
                        $"الفاتورة {invoice.Id} تشير لأمر غير موجود.");
                else if (!Same(invoice.SupplierCode,
                             order.SupplierCode))
                    errors.Add(
                        $"مورد الفاتورة {invoice.Id} يختلف عن "
                        + "مورد أمرها.");
                if (invoice.Status == SupplierInvoiceStatus.Blocked
                    && invoice.PayableAmount != 0m)
                    errors.Add(
                        $"الفاتورة المحجوبة {invoice.Id} بقابل "
                        + "دفع غير صفري.");
                decimal paid = PaidTotal(invoice.Id);
                if (paid > invoice.PayableAmount)
                    errors.Add(
                        $"دفعات الفاتورة {invoice.Id} تتجاوز "
                        + "قابل دفعها.");
                var expected = invoice.Status
                        == SupplierInvoiceStatus.Blocked
                    ? SupplierInvoiceStatus.Blocked
                    : paid == 0m
                        ? SupplierInvoiceStatus.MatchedUnpaid
                        : paid >= invoice.PayableAmount
                            ? SupplierInvoiceStatus.Paid
                            : SupplierInvoiceStatus.PartiallyPaid;
                if (invoice.Status != expected)
                    errors.Add(
                        $"حالة الفاتورة {invoice.Id} لا تطابق "
                        + "دفعاتها المحفوظة.");
            }
            foreach (var payment in _payments)
                if (!_invoices.Any(i => Same(i.Id, payment.InvoiceId)))
                    errors.Add(
                        $"الدفعة {payment.Id} تشير لفاتورة غير موجودة.");

            // إعادة تشغيل دفتر المخزون: كل رصيد محفوظ يجب
            // أن يساوي ناتج حركاته بمتوسط التكلفة القائم.
            var positions = new Dictionary<
                (string, string), StockPosition>();
            foreach (var entry in _ledger)
            {
                var key = (entry.WarehouseCode, entry.ItemCode);
                var before = positions.TryGetValue(key, out var found)
                    ? found
                    : StockPosition.Empty;
                bool inbound = entry.Kind is
                    StockMovementKind.Opening
                    or StockMovementKind.Receipt
                    or StockMovementKind.TransferIn
                    or StockMovementKind.AdjustmentIncrease;
                var applied = WarehouseLogic.Apply(
                    before,
                    new StockMovementInput(
                        entry.Kind, entry.Quantity,
                        inbound ? entry.UnitCostApplied : null),
                    allowNegativeStock: before.Quantity
                        - entry.Quantity < 0m && !inbound);
                if (!applied.IsValid)
                {
                    errors.Add(
                        $"حركة المخزون {entry.Id} لا تُعاد: "
                        + string.Join(" ", applied.Validation.Errors));
                    continue;
                }
                if (applied.Position.Quantity
                        != entry.BalanceQuantity
                    || applied.Position.Value != entry.BalanceValue
                    || applied.MovementValue != entry.MovementValue)
                    errors.Add(
                        $"رصيد حركة المخزون {entry.Id} لا يساوي "
                        + "إعادة تشغيل دفترها.");
                positions[key] = applied.Position;
            }

            foreach (var snapshot in _bank)
                errors.AddRange(VerifyBankReconciliation(snapshot)
                    .Select(e => "لقطة التسوية " + snapshot.Id
                        + ": " + e));
            return errors;
        }

        private static List<T> Copy<T>(IReadOnlyList<T>? items) =>
            items == null ? new List<T>() : items.ToList();

        private static bool Same(string? left, string? right) =>
            string.Equals(
                (left ?? string.Empty).Trim(),
                (right ?? string.Empty).Trim(),
                StringComparison.Ordinal);
    }
}
