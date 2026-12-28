
namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>نوع حركة مخزن. الكمية دائمًا موجبة والاتجاه من النوع.</summary>
    public enum StockMovementKind
    {
        Opening = 0,            // رصيد افتتاحي (وارد بسعر)
        Receipt = 1,            // وارد شراء/مرتجع عميل (بسعر)
        Issue = 2,              // منصرف لمشروع/عميل (بمتوسط التكلفة)
        TransferOut = 3,        // تحويل صادر لمخزن آخر
        TransferIn = 4,         // تحويل وارد من مخزن آخر
        AdjustmentIncrease = 5, // تسوية زيادة (جرد)
        AdjustmentDecrease = 6  // تسوية نقص (جرد/تالف)
    }

    /// <summary>
    /// رصيد صنف في مخزن واحد: كمية وقيمة، ومتوسط التكلفة مشتق
    /// منهما فلا يختلف عنهما أبدًا. القيمة هي المرجع المالي.
    /// </summary>
    public sealed record StockPosition(decimal Quantity, decimal Value)
    {
        public static StockPosition Empty => new(0m, 0m);

        /// <summary>متوسط التكلفة المرجح الحالي (صفر عند نفاد الكمية).</summary>
        public decimal AverageCost =>
            Quantity == 0m ? 0m : Value / Quantity;
    }

    /// <summary>حركة مخزن واحدة كما تُدخل؛ السعر مطلوب للوارد فقط.</summary>
    public sealed record StockMovementInput(
        StockMovementKind Kind,
        decimal Quantity,
        decimal? UnitCost = null);

    /// <summary>نتيجة تطبيق حركة: الرصيد الجديد وقيمة الحركة نفسها.</summary>
    public sealed record StockMovementResult(
        SharedValidation Validation,
        StockPosition Position,
        decimal MovementValue,
        decimal UnitCostApplied)
    {
        public bool IsValid => Validation.IsValid;
    }

    public enum ReorderState
    {
        Ok = 0,
        Low = 1,   // عند حد الطلب أو دونه
        Out = 2    // نافد
    }

    /// <summary>
    /// منطق المخزن النقي (موجة 3): متوسط تكلفة مرجح متحرك —
    /// الوارد بسعره يعيد حساب المتوسط، والمنصرف يُقيَّم بالمتوسط
    /// لحظة صرفه. لا رصيد سالب افتراضيًا. صرف آخر كمية يصفّر
    /// القيمة تمامًا فلا يتبقى كسر قرش يتيم. لا قاعدة ولا واجهة:
    /// التكامل المستقبلي يخزّن الحركات ويشتق الرصيد منها.
    /// </summary>
    public static class WarehouseLogic
    {
        private static bool IsInbound(StockMovementKind kind) =>
            kind is StockMovementKind.Opening
                or StockMovementKind.Receipt
                or StockMovementKind.TransferIn
                or StockMovementKind.AdjustmentIncrease;

        /// <summary>هل يحتاج النوع سعر وحدة مُدخلًا؟ (الوارد الخارجي نعم، المنصرف لا).</summary>
        public static bool RequiresUnitCost(StockMovementKind kind) =>
            kind is StockMovementKind.Opening
                or StockMovementKind.Receipt
                or StockMovementKind.TransferIn;

        public static StockMovementResult Apply(
            StockPosition position,
            StockMovementInput movement,
            bool allowNegativeStock = false)
        {
            var errors = new List<string>();
            if (movement.Quantity <= 0m)
                errors.Add("كمية الحركة يجب أن تكون أكبر من صفر.");
            if (RequiresUnitCost(movement.Kind))
            {
                if (!movement.UnitCost.HasValue)
                    errors.Add("حركة الوارد تحتاج سعر وحدة.");
                else if (movement.UnitCost.Value < 0m)
                    errors.Add("سعر الوحدة لا يكون سالبًا.");
            }
            if (errors.Count > 0)
                return new StockMovementResult(
                    SharedValidation.From(errors), position, 0m, 0m);

            if (IsInbound(movement.Kind))
            {
                // تسوية الزيادة بلا سعر تُقيَّم بالمتوسط الحالي إن وُجد.
                decimal unitCost = movement.UnitCost ?? position.AverageCost;
                decimal value = SharedMoney.Round2(movement.Quantity * unitCost);
                var next = new StockPosition(
                    position.Quantity + movement.Quantity,
                    SharedMoney.Round2(position.Value + value));
                return new StockMovementResult(
                    SharedValidation.Ok(), next, value, unitCost);
            }

            // منصرف بأنواعه: يُقيَّم بمتوسط التكلفة الحالي.
            if (!allowNegativeStock && movement.Quantity > position.Quantity)
            {
                return new StockMovementResult(
                    SharedValidation.Fail(
                        $"المنصرف ({movement.Quantity}) أكبر من الرصيد المتاح ({position.Quantity})."),
                    position, 0m, position.AverageCost);
            }

            decimal avg = position.AverageCost;
            decimal remainingQty = position.Quantity - movement.Quantity;
            // صرف الرصيد كله يأخذ القيمة كلها: لا بقايا كسور.
            decimal issueValue = remainingQty == 0m
                ? position.Value
                : SharedMoney.Round2(movement.Quantity * avg);
            var after = new StockPosition(
                remainingQty,
                remainingQty == 0m
                    ? 0m
                    : SharedMoney.Round2(position.Value - issueValue));
            return new StockMovementResult(
                SharedValidation.Ok(), after, issueValue, avg);
        }

        /// <summary>
        /// تحويل بين مخزنين ذرّيًا في الحساب: يخرج من المصدر
        /// بمتوسطه ويدخل الهدف بنفس القيمة تمامًا، فمجموع قيمة
        /// المخزنين لا يتغير بالتحويل.
        /// </summary>
        public static (StockMovementResult Source, StockMovementResult Destination)
            Transfer(
                StockPosition source,
                StockPosition destination,
                decimal quantity,
                bool allowNegativeStock = false)
        {
            var outResult = Apply(
                source,
                new StockMovementInput(StockMovementKind.TransferOut, quantity),
                allowNegativeStock);
            if (!outResult.IsValid)
                return (outResult, new StockMovementResult(
                    outResult.Validation, destination, 0m, 0m));

            decimal unitCost = quantity == 0m
                ? 0m
                : outResult.MovementValue / quantity;
            var inResult = Apply(
                destination,
                new StockMovementInput(
                    StockMovementKind.TransferIn, quantity, unitCost));
            // قيمة الوارد هي قيمة الصادر حرفيًا مهما كان تقريب سعر الوحدة.
            inResult = inResult with
            {
                MovementValue = outResult.MovementValue,
                Position = new StockPosition(
                    destination.Quantity + quantity,
                    SharedMoney.Round2(destination.Value + outResult.MovementValue))
            };
            return (outResult, inResult);
        }

        /// <summary>
        /// فرق جرد: المعدود ناقص الدفتري كميةً وقيمةً بالمتوسط
        /// الحالي. موجب = زيادة، سالب = نقص. لا يغيّر الرصيد —
        /// التسوية حركة مستقلة تُعتمد كغيرها.
        /// </summary>
        public static (decimal QuantityVariance, decimal ValueVariance)
            StocktakeVariance(StockPosition position, decimal countedQuantity)
        {
            decimal qtyVariance = countedQuantity - position.Quantity;
            decimal valueVariance = countedQuantity == 0m && position.Quantity != 0m
                ? -position.Value
                : SharedMoney.Round2(qtyVariance * position.AverageCost);
            return (qtyVariance, valueVariance);
        }

        /// <summary>حالة حد الطلب: نافد، أو عند الحد/دونه، أو سليم.</summary>
        public static ReorderState ReorderStatus(
            decimal quantity, decimal reorderPoint)
        {
            if (quantity <= 0m) return ReorderState.Out;
            if (reorderPoint > 0m && quantity <= reorderPoint)
                return ReorderState.Low;
            return ReorderState.Ok;
        }

        /// <summary>إجمالي قيمة أرصدة (مخزن أو كل المخازن) بقرشين.</summary>
        public static decimal TotalValue(IEnumerable<StockPosition> positions) =>
            SharedMoney.Round2(positions.Sum(p => p.Value));
    }
}
