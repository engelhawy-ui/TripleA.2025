using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>
    /// سجل تصنيف الكيانات المالية المؤرخة المحروسة بقفل
    /// الفترة (نقطة Claude 1، مرحلة أولى) وحقل تاريخ كلٍّ
    /// منها واسمها العربي لرسائل الرفض. ما لم يُصنَّف هنا
    /// لا يحرسه قفل الفترة بعد — التصنيف الكامل لبقية
    /// جداول المال (مستخلصات، مصروف موقع، حجز خامات،
    /// اتحاد ملاك قديم، مقدم خدمة، توزيع شركاء) مرحلة
    /// تالية صريحة، لا تفعيل جزئي صامت يدّعي الكل.
    /// اختبار السجل يثبّت هذه القائمة حرفيًا فأي حذف أو
    /// إعادة تسمية لحقل تاريخ يُسقطه.
    /// </summary>
    public static class PeriodGuardRegistry
    {
        public sealed record GuardedEntity(
            Type EntityType,
            string ArabicName,
            string DatePropertyName,
            Func<object, DateTime> DateOf,
            bool ReversalProtected);

        public static readonly IReadOnlyList<GuardedEntity> Guarded =
            new List<GuardedEntity>
            {
                new(typeof(Transaction), "حركة عميل",
                    nameof(Transaction.Date),
                    e => ((Transaction)e).Date, true),
                new(typeof(TreasuryTransaction), "حركة خزينة",
                    nameof(TreasuryTransaction.Date),
                    e => ((TreasuryTransaction)e).Date, true),
                new(typeof(SupplierPayment), "دفعة مورد",
                    nameof(SupplierPayment.PaymentDate),
                    e => ((SupplierPayment)e).PaymentDate, true),
                new(typeof(OfficeExpense), "مصروف مكتب",
                    nameof(OfficeExpense.Date),
                    e => ((OfficeExpense)e).Date, true),
                new(typeof(PurchaseInvoice), "فاتورة مشتريات",
                    nameof(PurchaseInvoice.InvoiceDate),
                    e => ((PurchaseInvoice)e).InvoiceDate, true),
                new(typeof(ContractPayment), "دفعة عقد",
                    nameof(ContractPayment.PaymentDate),
                    e => ((ContractPayment)e).PaymentDate, false),
                new(typeof(PartnerCurrentEntry), "قيد حساب شريك",
                    nameof(PartnerCurrentEntry.EntryDate),
                    e => ((PartnerCurrentEntry)e).EntryDate, false),
            };

        private static readonly IReadOnlyDictionary<Type, GuardedEntity>
            ByType = Guarded.ToDictionary(g => g.EntityType);

        public static GuardedEntity? For(object entity)
            => ByType.TryGetValue(entity.GetType(), out var g)
                ? g : null;

        public static bool IsGuarded(object entity)
            => ByType.ContainsKey(entity.GetType());
    }

    /// <summary>
    /// نطاق استثناء مسمى ومسبب لحذف فيزيائي لحركة مالية
    /// مسجلة (نقطة Claude 2): لا يُفتح إلا لاستثناء نظامي
    /// معتمد بعينه (مرآة مكررة/شاذة، تنظيف مكررات) وسببه
    /// يدخل رسالة/تدقيق الحفظ. لا يُستخدم حول حذف يباشره
    /// المستخدم من الواجهة أبدًا — ذاك عكس لا حذف.
    /// الحذف داخل فترة مقفلة يبقى مرفوضًا حتى داخل النطاق:
    /// الاستثناء من منع الحذف لا من قفل الفترة.
    /// </summary>
    public static class FinancialDeleteExceptionScope
    {
        private static readonly AsyncLocal<int> Depth = new();
        private static readonly AsyncLocal<string?> Reason = new();

        public static bool IsActive => Depth.Value > 0;
        public static string? CurrentReason
            => Depth.Value > 0 ? Reason.Value : null;

        public static IDisposable Begin(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException(
                    "استثناء الحذف المالي يتطلب سببًا مسمى.",
                    nameof(reason));
            Depth.Value++;
            var previous = Reason.Value;
            Reason.Value = reason.Trim();
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly string? _previous;
            private bool _disposed;
            public Scope(string? previous) => _previous = previous;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                Depth.Value = Math.Max(0, Depth.Value - 1);
                Reason.Value = _previous;
            }
        }
    }

    /// <summary>
    /// نطاق قيد تسوية معتمد داخل فترة إقفال مبدئي فقط
    /// (نقطة Claude 1): مقيد بسبب مسمى، ولا يخترق فترة
    /// مقفلة نهائيًا أبدًا، ولا يبيح حذفًا فيزيائيًا.
    /// </summary>
    public static class ApprovedPeriodAdjustmentScope
    {
        private static readonly AsyncLocal<int> Depth = new();
        private static readonly AsyncLocal<string?> Reason = new();

        public static bool IsActive => Depth.Value > 0;
        public static string? CurrentReason
            => Depth.Value > 0 ? Reason.Value : null;

        public static IDisposable Begin(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException(
                    "قيد التسوية في إقفال مبدئي يتطلب سببًا مسمى.",
                    nameof(reason));
            Depth.Value++;
            var previous = Reason.Value;
            Reason.Value = reason.Trim();
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly string? _previous;
            private bool _disposed;
            public Scope(string? previous) => _previous = previous;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                Depth.Value = Math.Max(0, Depth.Value - 1);
                Reason.Value = _previous;
            }
        }
    }
}
