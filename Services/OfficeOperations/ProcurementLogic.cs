
namespace SimpleAccountingAppNew.Services.OfficeOperations
{
    // ================= المشتريات: طلب ← أمر ← استلام ← مطابقة ثلاثية =================

    public enum PurchaseRequisitionStatus
    {
        Draft = 0,          // مسودة
        Approved = 1,       // معتمد
        Rejected = 2,       // مرفوض
        ConvertedToOrder = 3, // حُوّل لأمر شراء
        Cancelled = 4       // ملغي
    }

    public enum PurchaseOrderStatus
    {
        Draft = 0,            // مسودة (لا التزام بعد)
        Approved = 1,         // معتمد/مُرسل — ينشأ الالتزام الملتزم
        PartiallyReceived = 2, // استلام جزئي
        FullyReceived = 3,    // استلام كامل
        Closed = 4,           // مغلق (اكتملت فوترته أو أُغلق يدويًا)
        Cancelled = 5         // ملغي — يُحرَّر الالتزام المتبقي
    }

    /// <summary>
    /// سطر شراء واحد. الخصم والضريبة نسبتان صريحتان على السطر
    /// (صفر يعني لا خصم/لا ضريبة بقرار المُدخل، لا افتراض قانوني).
    /// </summary>
    public sealed record ProcurementLine(
        string ItemCode,
        decimal Quantity,
        decimal UnitPrice,
        decimal DiscountPercent = 0m,
        decimal TaxPercent = 0m)
    {
        public decimal Gross => OfficeMoney.Round2(Quantity * UnitPrice);
        public decimal Discount => OfficeMoney.PercentOf(Gross, DiscountPercent);
        public decimal Net => Gross - Discount;
        public decimal Tax => OfficeMoney.PercentOf(Net, TaxPercent);
        public decimal Total => Net + Tax;
    }

    public sealed record PurchaseRequisition(
        string Id,
        string Requester,
        DateOnly Date,
        IReadOnlyList<ProcurementLine> Lines,
        PurchaseRequisitionStatus Status = PurchaseRequisitionStatus.Draft)
    {
        public decimal EstimatedTotal => Lines.Sum(l => l.Total);
    }

    public sealed record PurchaseOrder(
        string Id,
        string SupplierCode,
        DateOnly Date,
        IReadOnlyList<ProcurementLine> Lines,
        PurchaseOrderStatus Status = PurchaseOrderStatus.Draft,
        string? RequisitionId = null)
    {
        public decimal Total => Lines.Sum(l => l.Total);
        public decimal NetTotal => Lines.Sum(l => l.Net);
        public decimal TaxTotal => Lines.Sum(l => l.Tax);
    }

    /// <summary>سطر استلام: المستلم والمقبول؛ المرفوض مشتق فلا يختلف.</summary>
    public sealed record GoodsReceiptLine(
        string ItemCode,
        decimal ReceivedQuantity,
        decimal AcceptedQuantity)
    {
        public decimal RejectedQuantity => ReceivedQuantity - AcceptedQuantity;
    }

    public sealed record GoodsReceipt(
        string Id,
        string PurchaseOrderId,
        DateOnly Date,
        IReadOnlyList<GoodsReceiptLine> Lines);

    /// <summary>سطر فاتورة مورد كما وردت للمطابقة.</summary>
    public sealed record SupplierInvoiceLine(
        string ItemCode,
        decimal Quantity,
        decimal UnitPrice,
        decimal TaxPercent = 0m)
    {
        public decimal Net => OfficeMoney.Round2(Quantity * UnitPrice);
        public decimal Tax => OfficeMoney.PercentOf(Net, TaxPercent);
        public decimal Total => Net + Tax;
    }

    /// <summary>
    /// حدود سماح المطابقة — إعداد صريح من الإدارة، صفر يعني مطابقة
    /// تامة بلا أي سماح. لا قيمة افتراضية «معتادة» مخترعة.
    /// </summary>
    public sealed record ThreeWayMatchTolerances(
        decimal QuantityTolerancePercent,
        decimal PriceTolerancePercent);

    public enum ThreeWayMatchState
    {
        Matched = 0,   // مطابقة: يُعتمد الدفع بقيمة الفاتورة
        Blocked = 1    // محجوبة: فرق خارج السماح أو كمية غير مستلمة
    }

    public sealed record ThreeWayMatchLineResult(
        string ItemCode,
        decimal OrderedQuantity,
        decimal AcceptedQuantity,
        decimal PreviouslyInvoicedQuantity,
        decimal InvoicedQuantity,
        decimal OrderUnitPrice,
        decimal InvoiceUnitPrice,
        decimal PriceVarianceAmount,
        bool IsMatched,
        IReadOnlyList<string> Issues);

    public sealed record ThreeWayMatchResult(
        OfficeValidation Validation,
        ThreeWayMatchState State,
        IReadOnlyList<ThreeWayMatchLineResult> Lines,
        decimal InvoiceTotal,
        decimal AcceptedValue,
        decimal PayableAmount)
    {
        public bool IsMatched => State == ThreeWayMatchState.Matched;
    }

    /// <summary>
    /// منطق المشتريات النقي: دورة طلب/أمر/استلام، الالتزام الملتزم
    /// (Encumbrance) قبل الفاتورة، استحقاق المستلم غير المفوتر
    /// (GRNI)، والمطابقة الثلاثية أمر/استلام/فاتورة بسماح صريح.
    /// لا ترحيل محاسبي هنا — النتائج أرقام وحالات يستهلكها التكامل.
    /// </summary>
    public static class ProcurementLogic
    {
        // ---------- تحقق مشترك ----------

        private static List<string> ValidateLines(
            IReadOnlyList<ProcurementLine> lines, string docLabel)
        {
            var errors = new List<string>();
            if (lines.Count == 0)
                errors.Add($"{docLabel}: لا أسطر.");
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line.ItemCode))
                    errors.Add($"{docLabel}: سطر بلا كود صنف.");
                if (line.Quantity <= 0m)
                    errors.Add($"{docLabel} ({line.ItemCode}): الكمية يجب أن تكون أكبر من صفر.");
                if (line.UnitPrice < 0m)
                    errors.Add($"{docLabel} ({line.ItemCode}): سعر الوحدة لا يكون سالبًا.");
                OfficeMoney.RequirePercent(errors, line.DiscountPercent,
                    $"{docLabel} ({line.ItemCode}) خصم");
                OfficeMoney.RequirePercent(errors, line.TaxPercent,
                    $"{docLabel} ({line.ItemCode}) ضريبة");
            }
            var dup = lines.GroupBy(l => l.ItemCode)
                .FirstOrDefault(g => g.Count() > 1);
            if (dup != null)
                errors.Add($"{docLabel}: الصنف {dup.Key} مكرر — اجمعه في سطر واحد.");
            return errors;
        }

        public static OfficeValidation ValidateRequisition(PurchaseRequisition req)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(req.Id))
                errors.Add("طلب الشراء: الرقم مطلوب.");
            if (string.IsNullOrWhiteSpace(req.Requester))
                errors.Add("طلب الشراء: الطالب مطلوب.");
            errors.AddRange(ValidateLines(req.Lines, "طلب الشراء"));
            return OfficeValidation.From(errors);
        }

        public static OfficeValidation ValidateOrder(PurchaseOrder order)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(order.Id))
                errors.Add("أمر الشراء: الرقم مطلوب.");
            if (string.IsNullOrWhiteSpace(order.SupplierCode))
                errors.Add("أمر الشراء: المورد مطلوب.");
            errors.AddRange(ValidateLines(order.Lines, "أمر الشراء"));
            return OfficeValidation.From(errors);
        }

        // ---------- انتقالات الحالة ----------

        public static (OfficeValidation, PurchaseRequisition) TransitionRequisition(
            PurchaseRequisition req, PurchaseRequisitionStatus target)
        {
            bool allowed = (req.Status, target) switch
            {
                (PurchaseRequisitionStatus.Draft, PurchaseRequisitionStatus.Approved) => true,
                (PurchaseRequisitionStatus.Draft, PurchaseRequisitionStatus.Rejected) => true,
                (PurchaseRequisitionStatus.Draft, PurchaseRequisitionStatus.Cancelled) => true,
                (PurchaseRequisitionStatus.Approved, PurchaseRequisitionStatus.ConvertedToOrder) => true,
                (PurchaseRequisitionStatus.Approved, PurchaseRequisitionStatus.Cancelled) => true,
                _ => false
            };
            if (!allowed)
                return (OfficeValidation.Fail(
                    $"طلب الشراء: انتقال غير مسموح من {req.Status} إلى {target}."), req);
            if (target == PurchaseRequisitionStatus.Approved)
            {
                var v = ValidateRequisition(req);
                if (!v.IsValid) return (v, req);
            }
            return (OfficeValidation.Ok(), req with { Status = target });
        }

        /// <summary>
        /// اعتماد الأمر هو لحظة نشوء الالتزام الملتزم؛ المسودة والملغي
        /// لا التزام لهما. الإلغاء بعد استلام ممنوع (يُغلق بدلًا منه).
        /// </summary>
        public static (OfficeValidation, PurchaseOrder) TransitionOrder(
            PurchaseOrder order, PurchaseOrderStatus target,
            bool hasReceipts = false)
        {
            bool allowed = (order.Status, target) switch
            {
                (PurchaseOrderStatus.Draft, PurchaseOrderStatus.Approved) => true,
                (PurchaseOrderStatus.Draft, PurchaseOrderStatus.Cancelled) => true,
                (PurchaseOrderStatus.Approved, PurchaseOrderStatus.Cancelled) => !hasReceipts,
                (PurchaseOrderStatus.Approved, PurchaseOrderStatus.Closed) => true,
                (PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Closed) => true,
                (PurchaseOrderStatus.FullyReceived, PurchaseOrderStatus.Closed) => true,
                _ => false
            };
            if (!allowed)
                return (OfficeValidation.Fail(
                    $"أمر الشراء: انتقال غير مسموح من {order.Status} إلى {target}" +
                    (hasReceipts && target == PurchaseOrderStatus.Cancelled
                        ? " — وُجد استلام، أغلق الأمر بدل إلغائه." : ".")), order);
            if (target == PurchaseOrderStatus.Approved)
            {
                var v = ValidateOrder(order);
                if (!v.IsValid) return (v, order);
            }
            return (OfficeValidation.Ok(), order with { Status = target });
        }

        // ---------- الاستلام ----------

        /// <summary>
        /// تحقق استلام مقابل الأمر مع تراكم المقبول السابق لكل صنف.
        /// تجاوز كمية الأمر ممنوع ما لم يُسمح صراحة بنسبة سماح مُعدّة.
        /// </summary>
        public static OfficeValidation ValidateReceipt(
            PurchaseOrder order,
            GoodsReceipt receipt,
            IReadOnlyDictionary<string, decimal>? previouslyAccepted = null,
            decimal overReceiptTolerancePercent = 0m)
        {
            var errors = new List<string>();
            if (order.Status is PurchaseOrderStatus.Draft
                or PurchaseOrderStatus.Cancelled
                or PurchaseOrderStatus.Closed)
                errors.Add($"الاستلام: أمر الشراء بحالة {order.Status} لا يقبل استلامًا.");
            if (receipt.PurchaseOrderId != order.Id)
                errors.Add("الاستلام: لا يخص هذا أمر الشراء.");
            if (receipt.Lines.Count == 0)
                errors.Add("الاستلام: لا أسطر.");
            OfficeMoney.RequirePercent(errors, overReceiptTolerancePercent,
                "سماح تجاوز الاستلام");
            var dupReceipt = receipt.Lines.GroupBy(l => l.ItemCode)
                .FirstOrDefault(g => g.Count() > 1);
            if (dupReceipt != null)
                errors.Add(
                    $"الاستلام: الصنف {dupReceipt.Key} مكرر — اجمعه في سطر واحد.");

            var ordered = order.Lines.ToDictionary(l => l.ItemCode, l => l.Quantity);
            foreach (var line in receipt.Lines)
            {
                if (!ordered.TryGetValue(line.ItemCode, out var orderedQty))
                {
                    errors.Add($"الاستلام: الصنف {line.ItemCode} غير موجود في الأمر.");
                    continue;
                }
                if (line.ReceivedQuantity < 0m || line.AcceptedQuantity < 0m)
                    errors.Add($"الاستلام ({line.ItemCode}): الكميات لا تكون سالبة.");
                if (line.AcceptedQuantity > line.ReceivedQuantity)
                    errors.Add($"الاستلام ({line.ItemCode}): المقبول أكبر من المستلم.");
                decimal prev = previouslyAccepted != null
                    && previouslyAccepted.TryGetValue(line.ItemCode, out var p) ? p : 0m;
                decimal cap = orderedQty * (1m + overReceiptTolerancePercent / 100m);
                if (prev + line.AcceptedQuantity > cap)
                    errors.Add(
                        $"الاستلام ({line.ItemCode}): المقبول التراكمي " +
                        $"{prev + line.AcceptedQuantity} يتجاوز كمية الأمر {orderedQty}" +
                        (overReceiptTolerancePercent > 0m
                            ? $" وسماح {overReceiptTolerancePercent}%." : " بلا سماح تجاوز."));
            }
            return OfficeValidation.From(errors);
        }

        /// <summary>حالة الأمر المشتقة من المقبول التراكمي مقابل المطلوب.</summary>
        public static PurchaseOrderStatus DeriveReceiptStatus(
            PurchaseOrder order,
            IReadOnlyDictionary<string, decimal> acceptedCumulative)
        {
            if (order.Status is PurchaseOrderStatus.Draft
                or PurchaseOrderStatus.Cancelled
                or PurchaseOrderStatus.Closed)
                return order.Status;
            bool any = false, all = true;
            foreach (var line in order.Lines)
            {
                decimal acc = acceptedCumulative.TryGetValue(line.ItemCode, out var a)
                    ? a : 0m;
                if (acc > 0m) any = true;
                if (acc < line.Quantity) all = false;
            }
            if (all) return PurchaseOrderStatus.FullyReceived;
            return any ? PurchaseOrderStatus.PartiallyReceived
                       : PurchaseOrderStatus.Approved;
        }

        /// <summary>قيمة المقبول بأسعار الأمر (شاملة ضريبة السطر) — أساس GRNI.</summary>
        public static decimal AcceptedValue(
            PurchaseOrder order,
            IReadOnlyDictionary<string, decimal> acceptedCumulative)
        {
            decimal total = 0m;
            foreach (var line in order.Lines)
            {
                if (!acceptedCumulative.TryGetValue(line.ItemCode, out var acc)
                    || acc <= 0m) continue;
                var valued = line with { Quantity = acc };
                total += valued.Total;
            }
            return OfficeMoney.Round2(total);
        }

        // ---------- الالتزام الملتزم قبل الفاتورة ----------

        /// <summary>
        /// الالتزام الملتزم المتبقي: قيمة الأمر المعتمد غير المفوترة بعد.
        /// المسودة والملغي صفر؛ الفوترة تحرّره بقدرها ولا ينزل تحت الصفر.
        /// هذا التزام تعاقدي للمتابعة، لا مصروف ولا دائن مورد بعد.
        /// </summary>
        public static decimal CommittedOutstanding(
            PurchaseOrder order, decimal invoicedTotal)
        {
            if (order.Status is PurchaseOrderStatus.Draft
                or PurchaseOrderStatus.Cancelled)
                return 0m;
            if (invoicedTotal < 0m) invoicedTotal = 0m;
            decimal remaining = order.Total - invoicedTotal;
            return remaining <= 0m ? 0m : OfficeMoney.Round2(remaining);
        }

        /// <summary>
        /// المستلم المقبول غير المفوتر (GRNI): استحقاق تقديري بقيمة
        /// المقبول ناقص المفوتر، لا ينزل تحت الصفر.
        /// </summary>
        public static decimal ReceivedNotInvoiced(
            PurchaseOrder order,
            IReadOnlyDictionary<string, decimal> acceptedCumulative,
            decimal invoicedTotal)
        {
            decimal diff = AcceptedValue(order, acceptedCumulative) - invoicedTotal;
            return diff <= 0m ? 0m : OfficeMoney.Round2(diff);
        }

        // ---------- المطابقة الثلاثية ----------

        /// <summary>
        /// مطابقة فاتورة مورد مع الأمر والاستلام المقبول التراكمي،
        /// مع خصم المفوتر سابقًا فلا تُفوتر الكمية مرتين. تُحجب
        /// الفاتورة كلها (قابل للدفع = صفر) عند أي فرق خارج السماح
        /// الصريح؛ لا اعتماد جزئي صامت.
        /// </summary>
        public static ThreeWayMatchResult MatchThreeWay(
            PurchaseOrder order,
            IReadOnlyDictionary<string, decimal> acceptedCumulative,
            IReadOnlyList<SupplierInvoiceLine> invoiceLines,
            ThreeWayMatchTolerances tolerances,
            IReadOnlyDictionary<string, decimal>? previouslyInvoiced = null)
        {
            var errors = new List<string>();
            OfficeMoney.RequirePercent(errors, tolerances.QuantityTolerancePercent,
                "سماح كمية المطابقة");
            OfficeMoney.RequirePercent(errors, tolerances.PriceTolerancePercent,
                "سماح سعر المطابقة");
            if (invoiceLines.Count == 0)
                errors.Add("المطابقة: فاتورة بلا أسطر.");
            // تكرار الصنف داخل الفاتورة أو الأمر قد يتجاوز السقف
            // تراكميًا دون أن يراه فحص السطر الواحد — يُرفض صراحة.
            if (invoiceLines.GroupBy(l => l.ItemCode).Any(g => g.Count() > 1))
                errors.Add("المطابقة: صنف مكرر في الفاتورة — اجمعه في سطر واحد.");
            if (order.Lines.GroupBy(l => l.ItemCode).Any(g => g.Count() > 1))
                errors.Add("المطابقة: صنف مكرر في أمر الشراء — اجمعه في سطر واحد.");
            if (errors.Count > 0)
                return new ThreeWayMatchResult(
                    OfficeValidation.From(errors), ThreeWayMatchState.Blocked,
                    Array.Empty<ThreeWayMatchLineResult>(), 0m, 0m, 0m);

            var orderByItem = order.Lines.ToDictionary(l => l.ItemCode);
            var results = new List<ThreeWayMatchLineResult>();
            decimal invoiceTotal = 0m;

            foreach (var inv in invoiceLines)
            {
                invoiceTotal += inv.Total;
                var issues = new List<string>();
                if (!orderByItem.TryGetValue(inv.ItemCode, out var ord))
                {
                    issues.Add($"الصنف {inv.ItemCode} غير موجود في أمر الشراء.");
                    results.Add(new ThreeWayMatchLineResult(
                        inv.ItemCode, 0m, 0m, 0m, inv.Quantity, 0m,
                        inv.UnitPrice, 0m, false, issues));
                    continue;
                }
                decimal accepted = acceptedCumulative.TryGetValue(
                    inv.ItemCode, out var a) ? a : 0m;
                decimal prevInv = previouslyInvoiced != null
                    && previouslyInvoiced.TryGetValue(inv.ItemCode, out var p)
                    ? p : 0m;

                if (inv.Quantity <= 0m)
                    issues.Add("كمية الفاتورة يجب أن تكون أكبر من صفر.");
                if (inv.UnitPrice < 0m)
                    issues.Add("سعر الفاتورة لا يكون سالبًا.");

                decimal billableCap = accepted *
                    (1m + tolerances.QuantityTolerancePercent / 100m);
                if (prevInv + inv.Quantity > billableCap)
                    issues.Add(
                        $"المفوتر تراكميًا {prevInv + inv.Quantity} يتجاوز المقبول " +
                        $"المستلم {accepted}" +
                        (tolerances.QuantityTolerancePercent > 0m
                            ? $" وسماح {tolerances.QuantityTolerancePercent}%."
                            : " بلا سماح كمية."));
                if (prevInv + inv.Quantity > ord.Quantity *
                        (1m + tolerances.QuantityTolerancePercent / 100m))
                    issues.Add(
                        $"المفوتر تراكميًا يتجاوز كمية الأمر {ord.Quantity}.");

                decimal priceDiff = inv.UnitPrice - ord.UnitPrice;
                decimal allowedDiff = ord.UnitPrice *
                    tolerances.PriceTolerancePercent / 100m;
                if (Math.Abs(priceDiff) > allowedDiff)
                    issues.Add(
                        $"سعر الفاتورة {inv.UnitPrice} يختلف عن سعر الأمر " +
                        $"{ord.UnitPrice} بما يتجاوز سماح " +
                        $"{tolerances.PriceTolerancePercent}%.");

                decimal variance = OfficeMoney.Round2(priceDiff * inv.Quantity);
                results.Add(new ThreeWayMatchLineResult(
                    inv.ItemCode, ord.Quantity, accepted, prevInv,
                    inv.Quantity, ord.UnitPrice, inv.UnitPrice, variance,
                    issues.Count == 0, issues));
            }

            bool matched = results.All(r => r.IsMatched);
            decimal acceptedValue = AcceptedValue(order, acceptedCumulative);
            return new ThreeWayMatchResult(
                OfficeValidation.Ok(),
                matched ? ThreeWayMatchState.Matched : ThreeWayMatchState.Blocked,
                results,
                OfficeMoney.Round2(invoiceTotal),
                acceptedValue,
                matched ? OfficeMoney.Round2(invoiceTotal) : 0m);
        }
    }
}
